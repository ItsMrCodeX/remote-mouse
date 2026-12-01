using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using LanPad.Protocol.Diagnostics;
using LanPad.Protocol.Framing;
using LanPad.Protocol.Messages;
using LanPad.Protocol.Security;

namespace LanPad.Protocol.Client;

public enum ClientState
{
    Disconnected,
    Connecting,
    Pairing,
    Connected,
    Revoked,
    Failed
}

public sealed record PinPrompt(string ClientId, int AttemptsLeft, int RetryAfterSeconds);

public sealed record ClientConnectionInfo(
    string HostName,
    string? Fingerprint,
    string? Mac,
    bool PairingCompleted,
    bool PublicFirewall);

public sealed record RemoteClientOptions
{
    public required string DeviceId { get; init; }
    public required string DeviceName { get; init; }
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(8);
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public bool RespondToServerPings { get; init; } = true;
    public bool SendHeartbeat { get; init; } = true;
    public Func<PinPrompt, Task<string?>>? PinProvider { get; init; }
    public Func<string, string?, string?, Task>? SecretAcquired { get; init; }
}

public sealed class RemoteClientException(string code, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public string Code { get; } = code;
}

public sealed class RemoteClient(RemoteClientOptions options) : IAsyncDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<uint, PendingPing> _pendingPings = new();
    private readonly object _stateGate = new();

    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private SecureFrameCodec? _codec;
    private long _lastReceiveTicks;
    private long _pingSequence;
    private int _closed;
    private ClientState _state = ClientState.Disconnected;
    private string? _lastError;

    public ClientState State
    {
        get
        {
            lock (_stateGate)
            {
                return _state;
            }
        }
    }

    public string? LastError => _lastError;

    public string? HostName { get; private set; }

    public string? Fingerprint { get; private set; }

    public string? Mac { get; private set; }

    public LatencyTracker Latency { get; } = new();

    public event Action<ClientState, string?>? StateChanged;

    public event Action<LatencySnapshot>? LatencyChanged;

    public event Action<string>? ErrorReceived;

    public async Task<ClientConnectionInfo> ConnectAsync(
        IPAddress address,
        int port,
        string hostHint,
        byte[]? knownSecret,
        CancellationToken cancellationToken = default)
    {
        if (State is not (ClientState.Disconnected or ClientState.Failed))
        {
            throw new InvalidOperationException("El cliente ya tiene una conexión o la está abriendo.");
        }

        SetState(ClientState.Connecting, null);
        var tcp = new TcpClient(address.AddressFamily) { NoDelay = true };
        _tcp = tcp;

        try
        {
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token))
            {
                connectCts.CancelAfter(options.ConnectTimeout);
                try
                {
                    await tcp.ConnectAsync(address, port, connectCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new RemoteClientException("timeout", $"No se pudo conectar a {address}:{port} en {options.ConnectTimeout.TotalSeconds:0} s.", ex);
                }
                catch (System.Net.Sockets.SocketException ex)
                {
                    throw new RemoteClientException("rejected", $"La conexión a {address}:{port} fue rechazada o no hay ruta.", ex);
                }
            }

            _stream = tcp.GetStream();
            var clientNonce = RandomNumberGenerator.GetBytes(8);
            await SendPlainAsync(
                new HelloMessage(1, options.DeviceId, options.DeviceName, Convert.ToBase64String(clientNonce)),
                cancellationToken).ConfigureAwait(false);

            var first = await ReadHandshakeFrameAsync(options.HandshakeTimeout, cancellationToken).ConfigureAwait(false);
            if (first is null)
            {
                throw new RemoteClientException("rejected", "El PC cerró la conexión antes de responder.");
            }

            ClientConnectionInfo info;
            if (first.Type == FrameType.PairRequired)
            {
                info = await PairAsync(clientNonce, first, hostHint, cancellationToken).ConfigureAwait(false);
            }
            else if (first.Type == FrameType.AuthChallenge)
            {
                info = await AuthenticateAsync(clientNonce, first, knownSecret, cancellationToken).ConfigureAwait(false);
            }
            else if (first.Type == FrameType.Reject)
            {
                throw MapReject((RejectMessage)MessageSerializer.FromFrame(first));
            }
            else
            {
                throw new RemoteClientException("rejected", $"Respuesta inesperada del PC: {first.Type}.");
            }

            _lastReceiveTicks = Stopwatch.GetTimestamp();
            SetState(ClientState.Connected, null);
            _ = RunReceiveLoopAsync(_cts.Token);
            if (options.SendHeartbeat)
            {
                _ = RunPingLoopAsync(_cts.Token);
            }

            _ = RunWatchdogAsync(_cts.Token);
            return info;
        }
        catch (RemoteClientException ex)
        {
            _lastError = ex.Message;
            SetState(ClientState.Failed, ex.Message);
            await CloseSocketAsync().ConfigureAwait(false);
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetState(ClientState.Disconnected, "Conexión cancelada.");
            await CloseSocketAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            var wrapped = ex as RemoteClientException
                          ?? new RemoteClientException("rejected", $"Falló la conexión: {ex.Message}", ex);
            _lastError = wrapped.Message;
            SetState(ClientState.Failed, wrapped.Message);
            await CloseSocketAsync().ConfigureAwait(false);
            throw wrapped;
        }
    }

    public async Task SendAsync(IProtocolMessage message, CancellationToken cancellationToken = default)
    {
        if (State != ClientState.Connected || _codec is null)
        {
            throw new InvalidOperationException("No hay una sesión conectada.");
        }

        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sealedFrame = _codec.SealMessage(message);
            await FrameCodec.WriteAsync(_stream!, sealedFrame.Frame.Type, sealedFrame.Frame.Payload, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    public async Task<double> PingAsync(CancellationToken cancellationToken = default)
    {
        if (State != ClientState.Connected)
        {
            throw new InvalidOperationException("No hay una sesión conectada.");
        }

        var seq = unchecked((uint)Interlocked.Increment(ref _pingSequence));
        var waiter = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingPings[seq] = new PendingPing(Stopwatch.GetTimestamp(), waiter);
        Latency.PingSent();
        await SendAsync(new PingMessage(seq), cancellationToken).ConfigureAwait(false);

        try
        {
            return await waiter.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            _pendingPings.TryRemove(seq, out _);
            throw new RemoteClientException("timeout", "El PC no respondió al ping en 5 s.", ex);
        }
    }

    public async Task DisconnectAsync(string reason = "Desconectado por el usuario.")
    {
        SetState(ClientState.Disconnected, reason);
        await CloseSocketAsync().ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await CloseSocketAsync().ConfigureAwait(false);
        _cts.Dispose();
        _sendGate.Dispose();
    }

    private async Task<ClientConnectionInfo> PairAsync(
        byte[] clientNonce,
        Frame pairRequiredFrame,
        string hostHint,
        CancellationToken cancellationToken)
    {
        SetState(ClientState.Pairing, null);
        var required = (PairRequiredMessage)MessageSerializer.FromFrame(pairRequiredFrame);
        var serverNonce = ParseNonce(required.ServerNonce, "servidor");
        var sessionNonce = Combine(clientNonce, serverNonce);
        var aad = PairingCrypto.BuildAad(clientNonce, serverNonce);
        var attemptsLeft = 5;
        var retryAfter = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            if (options.PinProvider is null)
            {
                throw new RemoteClientException("pin_required", "El PC pide PIN y esta conexión no puede pedirlo.");
            }

            var pin = await options.PinProvider(new PinPrompt(hostHint, attemptsLeft, retryAfter)).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(pin))
            {
                throw new RemoteClientException("cancelled", "Emparejamiento cancelado.");
            }

            pin = pin.Trim();
            if (pin.Length != 6 || !pin.All(char.IsAsciiDigit))
            {
                attemptsLeft = Math.Max(0, attemptsLeft - 1);
                continue;
            }

            var key = PairingCrypto.DeriveKey(pin, clientNonce, serverNonce);
            var payload = new PairRequestPayload(options.DeviceId, options.DeviceName, Environment.TickCount64);
            var box = PairingCrypto.Seal(key, PairingPayloads.Serialize(payload), aad);
            await SendPlainAsync(
                new PairRequestMessage(Convert.ToBase64String(box.Nonce), Convert.ToBase64String(box.Ciphertext)),
                cancellationToken).ConfigureAwait(false);

            var response = await ReadHandshakeFrameAsync(options.HandshakeTimeout, cancellationToken).ConfigureAwait(false);
            if (response is null)
            {
                throw new RemoteClientException("rejected", "El PC cerró la conexión durante el emparejamiento.");
            }

            if (response.Type == FrameType.Reject)
            {
                var reject = (RejectMessage)MessageSerializer.FromFrame(response);
                if (reject.Code == "pin_incorrect")
                {
                    attemptsLeft = reject.AttemptsLeft;
                    continue;
                }

                throw MapReject(reject);
            }

            if (response.Type != FrameType.PairOk)
            {
                throw new RemoteClientException("rejected", $"Respuesta inesperada al PIN: {response.Type}.");
            }

            var pairOk = (PairOkMessage)MessageSerializer.FromFrame(response);
            PairOkPayload ok;
            try
            {
                var plaintext = PairingCrypto.Open(
                    key,
                    Convert.FromBase64String(pairOk.Nonce),
                    Convert.FromBase64String(pairOk.Cipher),
                    aad);
                ok = PairingPayloads.ParseOk(plaintext);
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException or System.Text.Json.JsonException or SecureChannelException)
            {
                throw new RemoteClientException("rejected", "La respuesta de emparejamiento no se pudo verificar.", ex);
            }

            byte[] secret;
            try
            {
                secret = Convert.FromBase64String(ok.Secret);
            }
            catch (FormatException ex)
            {
                throw new RemoteClientException("rejected", "El PC envió un secreto con formato inválido.", ex);
            }

            if (secret.Length != 32)
            {
                throw new RemoteClientException("rejected", "El secreto del PC no tiene 32 bytes.");
            }

            if (options.SecretAcquired is not null)
            {
                await options.SecretAcquired(ok.Secret, nullable(ok.Mac), nullable(ok.Fp)).ConfigureAwait(false);
            }

            Mac = nullable(ok.Mac);
            Fingerprint = ok.Fp;
            _codec = new SecureFrameCodec(secret, sessionNonce, isClient: true);
            await SendEncryptedAsync(new ReadyMessage(Environment.TickCount64), cancellationToken).ConfigureAwait(false);
            var authOk = await ReadEncryptedHandshakeAsync(options.HandshakeTimeout, cancellationToken).ConfigureAwait(false);
            HostName = authOk.DeviceName;
            return new ClientConnectionInfo(authOk.DeviceName, Fingerprint, Mac, true, authOk.PublicFirewall);
        }

        throw new RemoteClientException("cancelled", "Emparejamiento cancelado.");
    }

    private async Task<ClientConnectionInfo> AuthenticateAsync(
        byte[] clientNonce,
        Frame challengeFrame,
        byte[]? knownSecret,
        CancellationToken cancellationToken)
    {
        if (knownSecret is null || knownSecret.Length != 32)
        {
            throw new RemoteClientException("needs_pairing",
                "La PC espera una sesión emparejada y este celular no tiene el secreto. Revoca el dispositivo en la PC y vuelve a emparejar.");
        }

        var challenge = (AuthChallengeMessage)MessageSerializer.FromFrame(challengeFrame);
        var serverNonce = ParseNonce(challenge.ServerNonce, "servidor");
        var sessionNonce = Combine(clientNonce, serverNonce);
        _codec = new SecureFrameCodec(knownSecret, sessionNonce, isClient: true);

        await SendEncryptedAsync(new ReadyMessage(Environment.TickCount64), cancellationToken).ConfigureAwait(false);
        var authOk = await ReadEncryptedHandshakeAsync(options.HandshakeTimeout, cancellationToken).ConfigureAwait(false);
        HostName = authOk.DeviceName;
        return new ClientConnectionInfo(authOk.DeviceName, Fingerprint, Mac, false, authOk.PublicFirewall);
    }

    private async Task<AuthOkMessage> ReadEncryptedHandshakeAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var frame = await ReadHandshakeFrameAsync(timeout, cancellationToken).ConfigureAwait(false)
                    ?? throw new RemoteClientException("rejected", "El PC cerró la conexión.");

        if (frame.Type == FrameType.Reject)
        {
            throw MapReject((RejectMessage)MessageSerializer.FromFrame(frame));
        }

        try
        {
            return _codec!.OpenMessage(frame) as AuthOkMessage
                   ?? throw new RemoteClientException("rejected", $"Se esperaba AuthOk y llegó {frame.Type}.");
        }
        catch (SecureChannelException ex)
        {
            throw new RemoteClientException("rejected", "El PC no pudo autenticar la sesión.", ex);
        }
    }

    private async Task RunReceiveLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var frame = await FrameCodec.ReadAsync(_stream!, cancellationToken).ConfigureAwait(false);
                if (frame is null)
                {
                    await CloseFromLoopAsync("El PC cerró la conexión.", ClientState.Disconnected).ConfigureAwait(false);
                    return;
                }

                IProtocolMessage message;
                try
                {
                    message = _codec!.OpenMessage(frame);
                }
                catch (ReplayDetectedException ex)
                {
                    await CloseFromLoopAsync($"Frame repetido: {ex.Message}", ClientState.Failed).ConfigureAwait(false);
                    return;
                }
                catch (SecureChannelException ex)
                {
                    await CloseFromLoopAsync($"Frame no autenticado: {ex.Message}", ClientState.Failed).ConfigureAwait(false);
                    return;
                }
                catch (LanPad.Protocol.Messages.ProtocolViolationException ex)
                {
                    await CloseFromLoopAsync($"Mensaje inválido: {ex.Message}", ClientState.Failed).ConfigureAwait(false);
                    return;
                }

                _lastReceiveTicks = Stopwatch.GetTimestamp();
                switch (message)
                {
                    case PingMessage ping when options.RespondToServerPings:
                        await SendAsync(new PongMessage(ping.Seq), cancellationToken).ConfigureAwait(false);
                        break;
                    case PongMessage pong:
                        HandlePong(pong);
                        break;
                    case RevokedMessage revoked:
                        _lastError = revoked.Reason;
                        SetState(ClientState.Revoked, revoked.Reason);
                        await CloseSocketAsync().ConfigureAwait(false);
                        return;
                    case ErrorMessage error:
                        _lastError = error.Message;
                        ErrorReceived?.Invoke(error.Message);
                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (EndOfStreamException)
        {
            await CloseFromLoopAsync("El frame del PC llegó truncado.", ClientState.Failed).ConfigureAwait(false);
        }
        catch (FrameTooLargeException ex)
        {
            await CloseFromLoopAsync(ex.Message, ClientState.Failed).ConfigureAwait(false);
        }
        catch (IOException)
        {
            await CloseFromLoopAsync("Se perdió la conexión con el PC.", ClientState.Disconnected).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            await CloseFromLoopAsync($"Error de recepción: {ex.Message}", ClientState.Failed).ConfigureAwait(false);
        }
    }

    private async Task RunPingLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(options.HeartbeatInterval, cancellationToken).ConfigureAwait(false);
                var seq = unchecked((uint)Interlocked.Increment(ref _pingSequence));
                _pendingPings[seq] = new PendingPing(Stopwatch.GetTimestamp(), null);
                Latency.PingSent();
                await SendAsync(new PingMessage(seq), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or ObjectDisposedException or SecureChannelException)
        {
            await CloseFromLoopAsync("Se perdió la conexión al enviar el heartbeat.", ClientState.Disconnected).ConfigureAwait(false);
        }
    }

    private async Task RunWatchdogAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                if (Stopwatch.GetElapsedTime(Interlocked.Read(ref _lastReceiveTicks)) > options.IdleTimeout)
                {
                    await CloseFromLoopAsync("El PC dejó de responder durante 5 s.", ClientState.Disconnected).ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void HandlePong(PongMessage pong)
    {
        if (!_pendingPings.TryRemove(pong.Seq, out var pending))
        {
            return;
        }

        var rtt = Stopwatch.GetElapsedTime(pending.SentTicks).TotalMilliseconds;
        Latency.PongReceived(rtt);
        pending.Waiter?.TrySetResult(rtt);
        LatencyChanged?.Invoke(Latency.Snapshot());
    }

    private async Task SendPlainAsync(IProtocolMessage message, CancellationToken cancellationToken)
    {
        var frame = MessageSerializer.ToFrame(message);
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteAsync(_stream!, frame.Type, frame.Payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task SendEncryptedAsync(IProtocolMessage message, CancellationToken cancellationToken)
    {
        var sealedFrame = _codec!.SealMessage(message);
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteAsync(_stream!, sealedFrame.Frame.Type, sealedFrame.Frame.Payload, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task<Frame?> ReadHandshakeFrameAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _cts.Token);
        linked.CancelAfter(timeout);
        try
        {
            return await FrameCodec.ReadAsync(_stream!, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_cts.IsCancellationRequested)
        {
            throw new RemoteClientException("timeout", $"El PC no respondió en {timeout.TotalSeconds:0} s.");
        }
    }

    private async Task CloseFromLoopAsync(string reason, ClientState state)
    {
        _lastError = reason;
        SetState(state, reason);
        await CloseSocketAsync().ConfigureAwait(false);
    }

    private async Task CloseSocketAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        try
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _tcp?.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        if (State == ClientState.Connected)
        {
            SetState(ClientState.Disconnected, _lastError);
        }
    }

    private void SetState(ClientState state, string? reason)
    {
        lock (_stateGate)
        {
            _state = state;
        }

        try
        {
            StateChanged?.Invoke(state, reason);
        }
        catch (Exception)
        {
            // Una vista rota no debe tumbar el socket.
        }
    }

    private static RemoteClientException MapReject(RejectMessage reject) => reject.Code switch
    {
        "busy" => new RemoteClientException("busy", "El PC ya tiene una sesión de control activa."),
        "version_mismatch" => new RemoteClientException("version_mismatch", "Las versiones de LanPad no coinciden."),
        "pin_incorrect" => new RemoteClientException("pin_incorrect", $"PIN incorrecto. Quedan {reject.AttemptsLeft} intentos."),
        "locked" => new RemoteClientException("locked",
            reject.RetryAfterSeconds > 0
                ? $"Demasiados intentos. Espera {reject.RetryAfterSeconds} s."
                : "Demasiados intentos. Espera un minuto."),
        "pairing_expired" => new RemoteClientException("pin_incorrect", "El PIN caducó. Pide uno nuevo en el PC."),
        _ => new RemoteClientException("rejected", reject.Message ?? $"El PC rechazó la conexión ({reject.Code}).")
    };

    private static byte[] ParseNonce(string value, string side)
    {
        try
        {
            var nonce = Convert.FromBase64String(value);
            if (nonce.Length != 8)
            {
                throw new RemoteClientException("rejected", $"El nonce del {side} no tiene 8 bytes.");
            }

            return nonce;
        }
        catch (FormatException ex)
        {
            throw new RemoteClientException("rejected", $"El nonce del {side} está corrupto.", ex);
        }
    }

    private static byte[] Combine(byte[] first, byte[] second)
    {
        var result = new byte[first.Length + second.Length];
        first.CopyTo(result, 0);
        second.CopyTo(result, first.Length);
        return result;
    }

    private static string? nullable(string value) => string.IsNullOrEmpty(value) ? null : value;

    private sealed record PendingPing(long SentTicks, TaskCompletionSource<double>? Waiter);
}


