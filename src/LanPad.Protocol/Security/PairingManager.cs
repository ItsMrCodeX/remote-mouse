using System.Security.Cryptography;

namespace LanPad.Protocol.Security;

public sealed class PairingManager
{
    public const int MaxAttempts = 5;
    public const int PinDigits = 6;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan DefaultPinLifetime = TimeSpan.FromMinutes(5);

    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<byte[]> _secretFactory;
    private readonly Func<string> _pinFactory;
    private readonly TimeSpan _pinLifetime;
    private readonly object _gate = new();
    private readonly Dictionary<string, AttemptState> _attempts = new(StringComparer.Ordinal);

    private ActiveChallenge? _current;
    private string? _pin;
    private DateTimeOffset? _pinExpiresAt;

    public PairingManager(
        Func<DateTimeOffset>? clock = null,
        Func<byte[]>? secretFactory = null,
        Func<string>? pinFactory = null,
        TimeSpan? pinLifetime = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _secretFactory = secretFactory ?? (() => RandomNumberGenerator.GetBytes(32));
        _pinFactory = pinFactory ?? (() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6"));
        _pinLifetime = pinLifetime ?? DefaultPinLifetime;
    }

    public PairingChallenge? Current
    {
        get
        {
            lock (_gate)
            {
                if (_current is null || _pin is null || _pinExpiresAt is null || _clock() >= _pinExpiresAt)
                {
                    return null;
                }

                return new PairingChallenge(_current.DeviceId, _current.DeviceName, _pin,
                    RemainingSeconds(_pinExpiresAt.Value), AttemptsLeft(_current.DeviceId), 0);
            }
        }
    }

    /// <summary>
    /// PIN visible en ajustes y en el QR. Se reutiliza dentro de su ventana de 5 minutos
    /// y se renueva al completar un emparejamiento o al caducar.
    /// </summary>
    public PairingDisplay EnsurePin()
    {
        lock (_gate)
        {
            var now = _clock();
            EnsurePinLocked(now);
            return new PairingDisplay(_pin!, RemainingSeconds(_pinExpiresAt!.Value), MaxAttempts);
        }
    }

    public PairingStart Begin(string deviceId, string deviceName, byte[] clientNonce)
    {
        lock (_gate)
        {
            var now = _clock();
            if (IsLocked(deviceId, now, out var retryAfter))
            {
                _current = null;
                return new PairingStart(null, deviceId, deviceName, 0, 0, retryAfter);
            }

            ResetExpiredLock(deviceId, now);
            EnsurePinLocked(now);
            _current = new ActiveChallenge(deviceId, deviceName, _pin!, _pinExpiresAt!.Value, clientNonce.ToArray(), now);
            return new PairingStart(_current.Pin, _current.DeviceId, _current.DeviceName,
                RemainingSeconds(_current.ExpiresAt), AttemptsLeft(deviceId), 0);
        }
    }

    public PairingResult Complete(string deviceId, string pin)
    {
        lock (_gate)
        {
            var now = _clock();
            if (IsLocked(deviceId, now, out var retryAfter))
            {
                return new PairingResult(PairingOutcome.Locked, 0, retryAfter, null);
            }

            ResetExpiredLock(deviceId, now);
            var challenge = _current;
            if (challenge is null || !string.Equals(challenge.DeviceId, deviceId, StringComparison.Ordinal))
            {
                return new PairingResult(PairingOutcome.NoChallenge, AttemptsLeft(deviceId), 0, null);
            }

            if (now >= challenge.ExpiresAt)
            {
                _current = null;
                InvalidatePinLocked();
                return new PairingResult(PairingOutcome.Expired, AttemptsLeft(deviceId), 0, null);
            }

            if (!PinsEqual(challenge.Pin, pin))
            {
                var state = GetState(deviceId);
                state.Failures++;
                if (state.Failures >= MaxAttempts)
                {
                    state.LockedUntil = now + LockoutDuration;
                    _current = null;
                    InvalidatePinLocked();
                    return new PairingResult(PairingOutcome.Locked, 0, (int)LockoutDuration.TotalSeconds, null);
                }

                return new PairingResult(PairingOutcome.PinIncorrect, MaxAttempts - state.Failures, 0, null);
            }

            _attempts.Remove(deviceId);
            _current = null;
            InvalidatePinLocked();
            return new PairingResult(PairingOutcome.Success, MaxAttempts, 0, _secretFactory());
        }
    }

    public void Cancel(string deviceId)
    {
        lock (_gate)
        {
            if (_current is not null && string.Equals(_current.DeviceId, deviceId, StringComparison.Ordinal))
            {
                _current = null;
            }
        }
    }

    /// <summary>
    /// Cuenta un intento fallido sin comparar el PIN. Se usa cuando el contenido cifrado
    /// no se puede abrir, que es la prueba real de que el PIN no era el correcto.
    /// </summary>
    public PairingResult RegisterFailure(string deviceId)
    {
        lock (_gate)
        {
            var now = _clock();
            if (IsLocked(deviceId, now, out var retryAfter))
            {
                return new PairingResult(PairingOutcome.Locked, 0, retryAfter, null);
            }

            ResetExpiredLock(deviceId, now);
            var state = GetState(deviceId);
            state.Failures++;
            if (state.Failures >= MaxAttempts)
            {
                state.LockedUntil = now + LockoutDuration;
                if (_current is not null && string.Equals(_current.DeviceId, deviceId, StringComparison.Ordinal))
                {
                    _current = null;
                }

                InvalidatePinLocked();
                return new PairingResult(PairingOutcome.Locked, 0, (int)LockoutDuration.TotalSeconds, null);
            }

            return new PairingResult(PairingOutcome.PinIncorrect, MaxAttempts - state.Failures, 0, null);
        }
    }

    private void EnsurePinLocked(DateTimeOffset now)
    {
        if (_pin is not null && _pinExpiresAt is not null && now < _pinExpiresAt)
        {
            return;
        }

        _pin = _pinFactory();
        _pinExpiresAt = now + _pinLifetime;
        _current = null;
    }

    private void InvalidatePinLocked()
    {
        _pin = null;
        _pinExpiresAt = null;
    }

    private static bool PinsEqual(string expected, string provided)
    {
        if (provided.Length != PinDigits || !provided.All(char.IsAsciiDigit))
        {
            return false;
        }

        var a = System.Text.Encoding.ASCII.GetBytes(expected.PadLeft(PinDigits, '0'));
        var b = System.Text.Encoding.ASCII.GetBytes(provided);
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private AttemptState GetState(string deviceId)
    {
        if (!_attempts.TryGetValue(deviceId, out var state))
        {
            state = new AttemptState();
            _attempts[deviceId] = state;
        }

        return state;
    }

    private int AttemptsLeft(string deviceId)
        => _attempts.TryGetValue(deviceId, out var state)
            ? Math.Max(0, MaxAttempts - state.Failures)
            : MaxAttempts;

    private bool IsLocked(string deviceId, DateTimeOffset now, out int retryAfter)
    {
        retryAfter = 0;
        if (!_attempts.TryGetValue(deviceId, out var state) || state.LockedUntil is null)
        {
            return false;
        }

        if (state.LockedUntil > now)
        {
            retryAfter = Math.Max(1, (int)Math.Ceiling((state.LockedUntil.Value - now).TotalSeconds));
            return true;
        }

        return false;
    }

    private void ResetExpiredLock(string deviceId, DateTimeOffset now)
    {
        if (_attempts.TryGetValue(deviceId, out var state)
            && state.LockedUntil is not null
            && state.LockedUntil <= now)
        {
            state.LockedUntil = null;
            state.Failures = 0;
        }
    }

    private int RemainingSeconds(DateTimeOffset expiresAt)
        => Math.Max(0, (int)Math.Ceiling((expiresAt - _clock()).TotalSeconds));

    private sealed class AttemptState
    {
        public int Failures;
        public DateTimeOffset? LockedUntil;
    }

    private sealed record ActiveChallenge(
        string DeviceId,
        string DeviceName,
        string Pin,
        DateTimeOffset ExpiresAt,
        byte[] ClientNonce,
        DateTimeOffset StartedAt);
}

public sealed record PairingStart(
    string? Pin,
    string DeviceId,
    string DeviceName,
    int ExpiresInSeconds,
    int AttemptsLeft,
    int RetryAfterSeconds)
{
    public bool IsLocked => Pin is null && RetryAfterSeconds > 0;
    public bool HasPin => Pin is not null;
}

public sealed record PairingChallenge(
    string DeviceId,
    string DeviceName,
    string Pin,
    int ExpiresInSeconds,
    int AttemptsLeft,
    int RetryAfterSeconds);

public sealed record PairingDisplay(string Pin, int ExpiresInSeconds, int AttemptsLeft);

public enum PairingOutcome
{
    Success,
    PinIncorrect,
    Locked,
    Expired,
    NoChallenge
}

public sealed record PairingResult(
    PairingOutcome Outcome,
    int AttemptsLeft,
    int RetryAfterSeconds,
    byte[]? Secret);

