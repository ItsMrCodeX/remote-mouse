using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using LanPad.Protocol.Diagnostics;
using LanPad.Protocol.Framing;
using LanPad.Protocol.Messages;
using LanPad.Protocol.Security;

namespace LanPad.Protocol.Server;

/// <summary>
/// Servidor TCP del receptor. Acepta una sesión de control cada vez y delega
/// la inyección en IInputSink. No conoce Windows ni MAUI.
/// </summary>
public sealed class RemoteControlServer : IAsyncDisposable
{
    private readonly RemoteControlServerOptions _options;
    private readonly IPairedDeviceStore _store;
    private readonly IInputSink _sink;
    private readonly ConcurrentDictionary<long, Task> _sessions = new();
    private readonly object _statusGate = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private ClientSession? _active;
    private long _sessionSequence;
    private LatencySnapshot _lastLatency = new(null, 0, 0, 0, 0, 0);
    private string? _lastError;

    public RemoteControlServer(
        RemoteControlServerOptions options,
        IPairedDeviceStore store,
        IInputSink sink,
        PairingManager? pairing = null)
    {
        _options = options;
        _store = store;
        _sink = sink;
        Pairing = pairing ?? new PairingManager();
    }

    public PairingManager Pairing { get; }

    public int Port { get; private set; }

    public bool IsRunning => _cts is { IsCancellationRequested: false };

    public event Action<ServerStatus>? StatusChanged;

    public event Action<PairingChallenge>? PairingRequested;

    public event Action? PairingClosed;

    public event Action<string>? LastErrorChanged;

    public ServerStatus Status
    {
        get
        {
            var active = Volatile.Read(ref _active);
            var connected = active is { IsAuthenticated: true };
            var latency = connected ? active!.LatencySnapshot : _lastLatency;
            return new ServerStatus(
                IsRunning,
                Port,
                _options.HostName,
                _options.Identity.Fingerprint,
                connected ? active!.DeviceId : null,
                connected ? active!.DeviceName : null,
                connected ? active!.ClientAddress : null,
                latency,
                _lastError,
                connected ? active!.ConnectedSince : null);
        }
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_listener is not null)
        {
            throw new InvalidOperationException("El servidor ya está arrancado.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Any, _options.Port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptTask = Task.Run(() => AcceptLoopAsync(_cts.Token), CancellationToken.None);
        NotifyStatus();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    public async Task StopAsync()
    {        if (_cts is null)
        {
            return;
        }

        await _cts.CancelAsync().ConfigureAwait(false);
        _listener?.Stop();
        var active = Volatile.Read(ref _active);
        if (active is not null)
        {
            await active.CloseAsync("El receptor se está cerrando.", sendRevoked: false).ConfigureAwait(false);
        }

        if (_acceptTask is not null)
        {
            try
            {
                await _acceptTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        var pending = _sessions.Values.ToArray();
        if (pending.Length > 0)
        {
            try
            {
                await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
            }
            catch (OperationCanceledException)
            {
            }
        }

        _listener = null;
        _acceptTask = null;
        _cts.Dispose();
        _cts = null;
        NotifyStatus();
    }

    public async Task RevokeDeviceAsync(string deviceId)
    {
        var active = Volatile.Read(ref _active);
        if (active is not null && string.Equals(active.DeviceId, deviceId, StringComparison.Ordinal))
        {
            await active.CloseAsync("Dispositivo revocado en el PC.", sendRevoked: true).ConfigureAwait(false);
        }

        await _store.RevokeAsync(deviceId, CancellationToken.None).ConfigureAwait(false);
    }

    internal void SetLastError(string message)
    {
        _lastError = message;
        LastErrorChanged?.Invoke(message);
        NotifyStatus();
    }

    internal void ClearLastError()
    {
        if (_lastError is null)
        {
            return;
        }

        _lastError = null;
        NotifyStatus();
    }

    internal void RaisePairingRequested(PairingChallenge challenge)
        => PairingRequested?.Invoke(challenge);

    internal void RaisePairingClosed()
    {
        PairingClosed?.Invoke();
        NotifyStatus();
    }

    internal void NotifyStatus()
        => StatusChanged?.Invoke(Status);

    internal void OnSessionClosed(ClientSession session)
    {
        _lastLatency = session.LatencySnapshot;
        if (ReferenceEquals(Interlocked.CompareExchange(ref _active, null, session), session))
        {
            // La sesión activa quedó liberada.
        }

        NotifyStatus();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        var listener = _listener!;
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient tcp;
            try
            {
                tcp = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                SetLastError($"Error aceptando conexión: {ex.Message}");
                continue;
            }

            tcp.NoDelay = true;

            if (Volatile.Read(ref _active) is not null)
            {
                await RejectBusyAsync(tcp, cancellationToken).ConfigureAwait(false);
                tcp.Dispose();
                continue;
            }

            var session = new ClientSession(this, _options, _store, _sink, Pairing, tcp);
            if (Interlocked.CompareExchange(ref _active, session, null) is not null)
            {
                await RejectBusyAsync(tcp, cancellationToken).ConfigureAwait(false);
                tcp.Dispose();
                continue;
            }

            var id = Interlocked.Increment(ref _sessionSequence);
            var task = RunSessionAsync(session, id);
            _sessions[id] = task;
            NotifyStatus();
        }
    }

    private async Task RunSessionAsync(ClientSession session, long id)
    {
        try
        {
            await session.RunAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            SetLastError($"La sesión terminó con error: {ex.Message}");
        }
        finally
        {
            session.Dispose();
            OnSessionClosed(session);
            _sessions.TryRemove(id, out _);
        }
    }

    private static async Task RejectBusyAsync(TcpClient tcp, CancellationToken cancellationToken)
    {
        try
        {
            var stream = tcp.GetStream();
            using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                readCts.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    // Se lee el Hello para no cerrar el socket con datos pendientes: Windows
                    // manda un RST y el cliente perdería el Reject.
                    await FrameCodec.ReadAsync(stream, readCts.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is EndOfStreamException or OperationCanceledException or IOException)
                {
                }
            }

            var reject = MessageSerializer.ToFrame(new RejectMessage("busy", Message: "Ya hay una sesión de control activa."));
            await FrameCodec.WriteAsync(stream, reject.Type, reject.Payload, cancellationToken).ConfigureAwait(false);
            try
            {
                tcp.Client.Shutdown(SocketShutdown.Send);
            }
            catch (SocketException)
            {
            }

            await Task.Delay(75, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or TimeoutException or OperationCanceledException)
        {
        }
    }
}

