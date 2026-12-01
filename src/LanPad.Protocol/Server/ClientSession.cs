using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using LanPad.Protocol.Clipboard;
using LanPad.Protocol.Diagnostics;
using LanPad.Protocol.Framing;
using LanPad.Protocol.Messages;
using LanPad.Protocol.Security;

namespace LanPad.Protocol.Server;

internal sealed class ClientSession : IDisposable
{
    private readonly RemoteControlServer _server;
    private readonly RemoteControlServerOptions _options;
    private readonly IPairedDeviceStore _store;
    private readonly IInputSink _sink;
    private readonly PairingManager _pairing;
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private readonly ClipboardAssembler _clipboard = new();
    private readonly LatencyTracker _latency = new();
    private readonly PairingSourceLimiter _sourceLimiter = new();
    private readonly ConcurrentDictionary<uint, long> _pendingPings = new();

    private SecureFrameCodec? _codec;
    private long _lastReceiveTicks;
    private long _pingSequence;
    private int _closed;
    private int _released;
    private bool _pairingVisible;
    private string? _closeReason;

    public ClientSession(
        RemoteControlServer server,
        RemoteControlServerOptions options,
        IPairedDeviceStore store,
        IInputSink sink,
        PairingManager pairing,
        TcpClient tcp)
    {
        _server = server;
        _options = options;
        _store = store;
        _sink = sink;
        _pairing = pairing;
        _tcp = tcp;
        _stream = tcp.GetStream();
        ClientAddress = (tcp.Client.RemoteEndPoint as System.Net.IPEndPoint)?.Address.ToString();
    }

    public string? DeviceId { get; private set; }

    public string? DeviceName { get; private set; }

    public string? ClientAddress { get; }

    public bool IsAuthenticated { get; private set; }

    public DateTimeOffset? ConnectedSince { get; private set; }

    public LatencySnapshot LatencySnapshot => _latency.Snapshot();

    public async Task RunAsync()
    {
        try
        {
            var authenticated = await HandshakeAsync().ConfigureAwait(false);
            if (!authenticated)
            {
                await CloseAsync(_closeReason ?? "Handshake incompleto.", sendRevoked: false).ConfigureAwait(false);
                return;
            }

            IsAuthenticated = true;
            ConnectedSince = DateTimeOffset.UtcNow;
            _lastReceiveTicks = Stopwatch.GetTimestamp();
            _server.NotifyStatus();

            var pingTask = PingLoopAsync(_cts.Token);
            var watchdogTask = WatchdogAsync(_cts.Token);
            try
            {
                await ReadLoopAsync(_cts.Token).ConfigureAwait(false);
            }
            finally
            {
                await _cts.CancelAsync().ConfigureAwait(false);
                _tcp.Dispose();
                await ObserveAsync(pingTask).ConfigureAwait(false);
                await ObserveAsync(watchdogTask).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _server.SetLastError($"Falló la sesión: {ex.Message}");
        }
        finally
        {
            IsAuthenticated = false;
            ReleaseInputs();
            if (_pairingVisible)
            {
                _pairing.Cancel(DeviceId ?? string.Empty);
                _server.RaisePairingClosed();
                _pairingVisible = false;
            }

            _server.NotifyStatus();
        }
    }

    public async Task CloseAsync(string reason, bool sendRevoked)
    {
        _closeReason ??= reason;
        if (Interlocked.Exchange(ref _closed, 1) != 0)
        {
            return;
        }

        if (sendRevoked && IsAuthenticated)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await SendEncryptedAsync(new RevokedMessage(reason), timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or SecureChannelException)
            {
            }
        }

        try
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }

        _tcp.Dispose();
    }

    public void Dispose()
    {
        ReleaseInputs();
        _cts.Dispose();
        _sendGate.Dispose();
        _tcp.Dispose();
    }

    private async Task<bool> HandshakeAsync()
    {
        var helloFrame = await ReadFrameAsync(_options.HandshakeTimeout).ConfigureAwait(false);
        if (helloFrame is null)
        {
            _closeReason = "El celular cerró antes de saludar.";
            return false;
        }

        if (helloFrame.Type != FrameType.Hello)
        {
            await RejectAndCloseAsync("bad_request", "Se esperaba Hello.").ConfigureAwait(false);
            return false;
        }

        HelloMessage hello;
        try
        {
            hello = (HelloMessage)MessageSerializer.FromFrame(helloFrame);
        }
        catch (ProtocolViolationException)
        {
            await RejectAndCloseAsync("bad_request", "Hello no es válido.").ConfigureAwait(false);
            return false;
        }

        if (hello.ProtoVer != 1)
        {
            await RejectAndCloseAsync("version_mismatch", "La versión del protocolo no coincide.").ConfigureAwait(false);
            return false;
        }

        if (string.IsNullOrWhiteSpace(hello.DeviceId) || hello.DeviceId.Length > 128
            || string.IsNullOrWhiteSpace(hello.DeviceName) || hello.DeviceName.Length > 128)
        {
            await RejectAndCloseAsync("bad_request", "Identidad de dispositivo inválida.").ConfigureAwait(false);
            return false;
        }

        byte[] clientNonce;
        try
        {
            clientNonce = Convert.FromBase64String(hello.ClientNonce);
        }
        catch (FormatException)
        {
            await RejectAndCloseAsync("bad_request", "Nonce de cliente inválido.").ConfigureAwait(false);
            return false;
        }

        if (clientNonce.Length != 8)
        {
            await RejectAndCloseAsync("bad_request", "El nonce de cliente debe tener 8 bytes.").ConfigureAwait(false);
            return false;
        }

        DeviceId = hello.DeviceId;
        DeviceName = hello.DeviceName.Trim();

        PairedDevice? known;
        try
        {
            known = await _store.FindAsync(DeviceId, _cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _server.SetLastError($"No se pudo leer el dispositivo emparejado: {ex.Message}");
            await RejectAndCloseAsync("store_error", "No se pudo leer el almacén de dispositivos.").ConfigureAwait(false);
            return false;
        }

        if (known is { HasValidSecret: true })
        {
            return await AuthenticateKnownAsync(known, clientNonce).ConfigureAwait(false);
        }

        return await PairAsync(hello, clientNonce).ConfigureAwait(false);
    }

    private async Task<bool> AuthenticateKnownAsync(PairedDevice known, byte[] clientNonce)
    {
        var serverNonce = RandomNumberGenerator.GetBytes(8);
        var sessionNonce = Combine(clientNonce, serverNonce);

        await SendPlainAsync(new AuthChallengeMessage(Convert.ToBase64String(serverNonce)), _cts.Token).ConfigureAwait(false);
        _codec = new SecureFrameCodec(known.Secret, sessionNonce, isClient: false);

        Frame? readyFrame;
        try
        {
            readyFrame = await ReadFrameAsync(_options.HandshakeTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            await RejectAndCloseAsync("timeout", "El celular no completó la autenticación.").ConfigureAwait(false);
            return false;
        }

        if (readyFrame is null)
        {
            _closeReason = "El celular cerró durante la autenticación.";
            return false;
        }

        try
        {
            if (_codec.OpenMessage(readyFrame) is not ReadyMessage)
            {
                await RejectAndCloseAsync("bad_request", "Se esperaba Ready cifrado.").ConfigureAwait(false);
                return false;
            }
        }
        catch (SecureChannelException ex)
        {
            _server.SetLastError("Autenticación fallida: el frame no se pudo autenticar.");
            await RejectAndCloseAsync("rejected", "No se pudo autenticar la sesión.").ConfigureAwait(false);
            _ = ex;
            return false;
        }

        await SendEncryptedAsync(
            new AuthOkMessage(Environment.TickCount64, _options.HostName, _options.Features, _options.PublicFirewallProvider?.Invoke() ?? false),
            _cts.Token).ConfigureAwait(false);

        await SaveSeenAsync(known).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> PairAsync(HelloMessage hello, byte[] clientNonce)
    {
        var source = ClientAddress ?? "desconocida";
        if (_sourceLimiter.IsBlocked(source, out var sourceRetry))
        {
            await RejectAndCloseAsync("locked",
                $"Demasiados intentos desde esta dirección. Espera {sourceRetry} s.",
                attemptsLeft: 0,
                retryAfterSeconds: sourceRetry).ConfigureAwait(false);
            return false;
        }

        var serverNonce = RandomNumberGenerator.GetBytes(8);
        var sessionNonce = Combine(clientNonce, serverNonce);
        var start = _pairing.Begin(hello.DeviceId, DeviceName!, clientNonce);

        if (!start.HasPin)
        {
            await RejectAndCloseAsync("locked",
                $"Demasiados intentos. Espera {start.RetryAfterSeconds} s.",
                attemptsLeft: 0,
                retryAfterSeconds: start.RetryAfterSeconds).ConfigureAwait(false);
            return false;
        }

        var challenge = _pairing.Current!;
        _pairingVisible = true;
        _server.RaisePairingRequested(challenge);
        await SendPlainAsync(
            new PairRequiredMessage(Convert.ToBase64String(serverNonce), start.ExpiresInSeconds),
            _cts.Token).ConfigureAwait(false);

        var aad = PairingCrypto.BuildAad(clientNonce, serverNonce);
        var wait = TimeSpan.FromSeconds(Math.Max(30, start.ExpiresInSeconds));

        while (!_cts.IsCancellationRequested)
        {
            Frame? requestFrame;
            try
            {
                requestFrame = await ReadFrameAsync(wait).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                await RejectAndCloseAsync("pairing_expired", "El PIN caducó.").ConfigureAwait(false);
                return false;
            }

            if (requestFrame is null)
            {
                _closeReason = "El celular cerró durante el emparejamiento.";
                return false;
            }

            if (requestFrame.Type != FrameType.PairRequest)
            {
                await RejectAndCloseAsync("bad_request", "Se esperaba PairRequest.").ConfigureAwait(false);
                return false;
            }

            var current = _pairing.Current;
            if (current is null)
            {
                await RejectAndCloseAsync("pairing_expired", "El PIN ya no está activo.").ConfigureAwait(false);
                return false;
            }

            PairRequestMessage request;
            try
            {
                request = (PairRequestMessage)MessageSerializer.FromFrame(requestFrame);
            }
            catch (ProtocolViolationException)
            {
                await RejectAndCloseAsync("bad_request", "PairRequest no es válido.").ConfigureAwait(false);
                return false;
            }

            byte[]? plaintext;
            try
            {
                var key = PairingCrypto.DeriveKey(current.Pin, clientNonce, serverNonce);
                plaintext = PairingCrypto.Open(
                    key,
                    Convert.FromBase64String(request.Nonce),
                    Convert.FromBase64String(request.Cipher),
                    aad);
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                var failure = _pairing.RegisterFailure(hello.DeviceId);
                var sourceBlocked = _sourceLimiter.RegisterFailure(source);
                if (failure.Outcome == PairingOutcome.Locked || sourceBlocked)
                {
                    await RejectAndCloseAsync("locked",
                        $"Demasiados intentos. Espera {Math.Max(failure.RetryAfterSeconds, 60)} s.",
                        attemptsLeft: 0,
                        retryAfterSeconds: Math.Max(failure.RetryAfterSeconds, 60)).ConfigureAwait(false);
                    _server.RaisePairingClosed();
                    _pairingVisible = false;
                    return false;
                }

                await SendPlainAsync(
                    new RejectMessage("pin_incorrect", failure.AttemptsLeft, 0, "PIN incorrecto."),
                    _cts.Token).ConfigureAwait(false);
                continue;
            }

            PairRequestPayload payload;
            try
            {
                payload = PairingPayloads.ParseRequest(plaintext);
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or SecureChannelException)
            {
                await RejectAndCloseAsync("bad_request", "La identidad del PairRequest no es válida.").ConfigureAwait(false);
                return false;
            }

            if (!string.Equals(payload.DeviceId, hello.DeviceId, StringComparison.Ordinal))
            {
                await RejectAndCloseAsync("bad_request", "El dispositivo del PairRequest no coincide.").ConfigureAwait(false);
                return false;
            }

            var completed = _pairing.Complete(hello.DeviceId, current.Pin);
            if (completed.Outcome != PairingOutcome.Success || completed.Secret is null)
            {
                await RejectAndCloseAsync(completed.Outcome == PairingOutcome.Locked ? "locked" : "pairing_expired",
                    "El emparejamiento ya no está disponible.",
                    attemptsLeft: completed.AttemptsLeft,
                    retryAfterSeconds: completed.RetryAfterSeconds).ConfigureAwait(false);
                return false;
            }

            var pairingKey = PairingCrypto.DeriveKey(current.Pin, clientNonce, serverNonce);
            var ok = new PairOkPayload(
                Convert.ToBase64String(completed.Secret),
                _options.Mac ?? string.Empty,
                _options.Identity.Fingerprint);
            var box = PairingCrypto.Seal(pairingKey, PairingPayloads.Serialize(ok), aad);
            await SendPlainAsync(
                new PairOkMessage(Convert.ToBase64String(box.Nonce), Convert.ToBase64String(box.Ciphertext)),
                _cts.Token).ConfigureAwait(false);

            _codec = new SecureFrameCodec(completed.Secret, sessionNonce, isClient: false);
            Frame? readyFrame;
            try
            {
                readyFrame = await ReadFrameAsync(_options.HandshakeTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                await RejectAndCloseAsync("timeout", "El celular no confirmó el secreto.").ConfigureAwait(false);
                return false;
            }

            if (readyFrame is null)
            {
                _closeReason = "El celular cerró sin confirmar el secreto.";
                return false;
            }

            try
            {
                if (_codec.OpenMessage(readyFrame) is not ReadyMessage)
                {
                    await RejectAndCloseAsync("bad_request", "Se esperaba Ready cifrado.").ConfigureAwait(false);
                    return false;
                }
            }
            catch (SecureChannelException)
            {
                await RejectAndCloseAsync("rejected", "El secreto no se pudo confirmar.").ConfigureAwait(false);
                return false;
            }

            var device = new PairedDevice(
                hello.DeviceId,
                DeviceName!,
                completed.Secret,
                DateTimeOffset.UtcNow,
                DateTimeOffset.UtcNow,
                ClientAddress);
            try
            {
                await _store.SaveAsync(device, _cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _server.SetLastError($"No se pudo guardar el dispositivo: {ex.Message}");
                await RejectAndCloseAsync("store_error", "No se pudo guardar el emparejamiento.").ConfigureAwait(false);
                return false;
            }

            _server.RaisePairingClosed();
            _pairingVisible = false;
            _sourceLimiter.Reset(source);

            await SendEncryptedAsync(
                new AuthOkMessage(Environment.TickCount64, _options.HostName, _options.Features, _options.PublicFirewallProvider?.Invoke() ?? false),
                _cts.Token).ConfigureAwait(false);
            return true;
        }

        _pairing.Cancel(hello.DeviceId);
        return false;
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            Frame? frame;
            try
            {
                frame = await FrameCodec.ReadAsync(_stream, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (EndOfStreamException)
            {
                _server.SetLastError("El frame llegó truncado y se cerró la conexión.");
                break;
            }
            catch (FrameTooLargeException ex)
            {
                _server.SetLastError(ex.Message);
                break;
            }
            catch (IOException)
            {
                break;
            }

            if (frame is null)
            {
                _closeReason = "El celular cerró la conexión.";
                break;
            }

            IProtocolMessage message;
            try
            {
                message = _codec!.OpenMessage(frame);
            }
            catch (ReplayDetectedException ex)
            {
                _server.SetLastError(ex.Message);
                break;
            }
            catch (SecureChannelException ex)
            {
                _server.SetLastError($"Frame rechazado: {ex.Message}");
                break;
            }
            catch (ProtocolViolationException ex)
            {
                _server.SetLastError($"Mensaje inválido: {ex.Message}");
                break;
            }

            _lastReceiveTicks = Stopwatch.GetTimestamp();
            var dispatchStarted = Stopwatch.GetTimestamp();
            try
            {
                await DispatchAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _server.SetLastError($"No se pudo ejecutar la acción: {ex.Message}");
                await TrySendErrorAsync("action_failed", ex.Message, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                var dispatchMs = Stopwatch.GetElapsedTime(dispatchStarted).TotalMilliseconds;
                if (dispatchMs > 5)
                {
                    ProtocolTrace.Write($"dispatch {message.GetType().Name} {dispatchMs:0.0} ms");
                }
            }
        }

        await CloseAsync(_closeReason ?? "La sesión terminó.", sendRevoked: false).ConfigureAwait(false);
    }

    private async Task DispatchAsync(IProtocolMessage message, CancellationToken cancellationToken)
    {
        switch (message)
        {
            case PingMessage ping:
                await SendEncryptedAsync(new PongMessage(ping.Seq), cancellationToken).ConfigureAwait(false);
                break;
            case PongMessage pong:
                HandlePong(pong);
                break;
            case PointerMoveMessage move:
                if (move.Absolute)
                {
                    _sink.MoveAbsolute(Math.Clamp(move.X, 0, 1), Math.Clamp(move.Y, 0, 1));
                }
                else
                {
                    _sink.MoveRelative(Math.Clamp(move.X, -5000, 5000), Math.Clamp(move.Y, -5000, 5000));
                }

                break;
            case PointerButtonMessage button:
                if (button.Button is "left" or "right" or "middle")
                {
                    _sink.Button(button.Button, button.Down);
                }
                else
                {
                    await TrySendErrorAsync("bad_button", "Botón de ratón no permitido.", cancellationToken).ConfigureAwait(false);
                }

                break;
            case PointerScrollMessage scroll:
                _sink.Scroll(Math.Clamp(scroll.Dx, -100, 100), Math.Clamp(scroll.Dy, -100, 100));
                break;
            case KeyMessage key:
                if (key.Vk is < 1 or > 255)
                {
                    await TrySendErrorAsync("bad_key", "Código de tecla no válido.", cancellationToken).ConfigureAwait(false);
                    break;
                }

                _sink.Key(key.Vk, key.Down, key.Modifiers & 0x0F);
                break;
            case TextMessage text:
                if (text.Utf8.Length > 32_000)
                {
                    await TrySendErrorAsync("text_too_long", "El texto supera 32000 caracteres.", cancellationToken).ConfigureAwait(false);
                    break;
                }

                _sink.Text(text.Utf8);
                break;
            case MediaMessage media:
                _sink.Media(media.Action);
                break;
            case AppMessage app:
                _sink.App(app.Action, app.Id);
                break;
            case ClipboardMessage clipboard:
                try
                {
                    var complete = _clipboard.Add(clipboard);
                    if (complete is not null)
                    {
                        _sink.ClipboardText(complete);
                    }
                }
                catch (ProtocolViolationException ex)
                {
                    _clipboard.Reset();
                    await TrySendErrorAsync("bad_clipboard", ex.Message, cancellationToken).ConfigureAwait(false);
                }

                break;
            case PowerMessage power:
                _sink.Power(power.Action);
                break;
            default:
                break;
        }
    }

    private void HandlePong(PongMessage pong)
    {
        if (_pendingPings.TryRemove(pong.Seq, out var sentTicks))
        {
            var rttMs = Stopwatch.GetElapsedTime(sentTicks).TotalMilliseconds;
            _latency.PongReceived(rttMs);
        }

        foreach (var stale in _pendingPings.Where(p => Stopwatch.GetElapsedTime(p.Value) > TimeSpan.FromSeconds(30)).ToArray())
        {
            _pendingPings.TryRemove(stale.Key, out _);
        }

        _server.NotifyStatus();
    }

    private async Task PingLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(_options.HeartbeatInterval, cancellationToken).ConfigureAwait(false);
                var seq = unchecked((uint)Interlocked.Increment(ref _pingSequence));
                _pendingPings[seq] = Stopwatch.GetTimestamp();
                _latency.PingSent();
                await SendEncryptedAsync(new PingMessage(seq), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or SocketException or SecureChannelException or ObjectDisposedException)
        {
            await CloseAsync("Se perdió la conexión al enviar el heartbeat.", sendRevoked: false).ConfigureAwait(false);
        }
    }

    private async Task WatchdogAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                if (Stopwatch.GetElapsedTime(Interlocked.Read(ref _lastReceiveTicks)) > _options.IdleTimeout)
                {
                    _server.SetLastError($"Sin tráfico durante {_options.IdleTimeout.TotalSeconds:0} s; sesión cerrada.");
                    await CloseAsync("Sin tráfico del celular.", sendRevoked: false).ConfigureAwait(false);
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<Frame?> ReadFrameAsync(TimeSpan timeout)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        timeoutCts.CancelAfter(timeout);
        try
        {
            return await FrameCodec.ReadAsync(_stream, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!_cts.IsCancellationRequested)
        {
            throw new TimeoutException($"No llegó ningún frame en {timeout.TotalSeconds:0} s.");
        }
    }

    private async Task SendPlainAsync(IProtocolMessage message, CancellationToken cancellationToken)
    {
        var frame = MessageSerializer.ToFrame(message);
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await FrameCodec.WriteAsync(_stream, frame.Type, frame.Payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task SendEncryptedAsync(IProtocolMessage message, CancellationToken cancellationToken)
    {
        if (_codec is null)
        {
            throw new SecureChannelException("La sesión todavía no está cifrada.");
        }

        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var sealedFrame = _codec.SealMessage(message);
            await FrameCodec.WriteAsync(_stream, sealedFrame.Frame.Type, sealedFrame.Frame.Payload, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task TrySendErrorAsync(string code, string message, CancellationToken cancellationToken)
    {
        try
        {
            await SendEncryptedAsync(new ErrorMessage(code, message), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or SecureChannelException or OperationCanceledException)
        {
        }
    }

    private async Task RejectAndCloseAsync(
        string code,
        string message,
        int attemptsLeft = 0,
        int retryAfterSeconds = 0)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await SendPlainAsync(new RejectMessage(code, attemptsLeft, retryAfterSeconds, message), timeout.Token)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
        }

        _closeReason = message;
        await CloseAsync(message, sendRevoked: false).ConfigureAwait(false);
    }

    private async Task SaveSeenAsync(PairedDevice device)
    {
        try
        {
            await _store.SaveAsync(
                device with { LastSeen = DateTimeOffset.UtcNow, LastIp = ClientAddress, DeviceName = DeviceName ?? device.DeviceName },
                _cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _server.SetLastError($"No se pudo actualizar el último acceso: {ex.Message}");
        }
    }

    private void ReleaseInputs()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
        {
            return;
        }

        try
        {
            _sink.ReleaseAll();
        }
        catch (Exception ex)
        {
            _server.SetLastError($"No se pudieron liberar las teclas: {ex.Message}");
        }
    }

    private static byte[] Combine(byte[] first, byte[] second)
    {
        var result = new byte[first.Length + second.Length];
        first.CopyTo(result, 0);
        second.CopyTo(result, first.Length);
        return result;
    }

    private static async Task ObserveAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception)
        {
        }
    }
}

