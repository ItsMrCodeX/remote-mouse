namespace LanPad.Protocol.Security;

/// <summary>
/// Freno adicional por dirección de origen. El deviceId lo elige el cliente y se puede
/// rotar; la IP de la conexión TCP no. Diez fallos en un minuto bloquean esa IP.
/// </summary>
public sealed class PairingSourceLimiter(
    Func<DateTimeOffset>? clock = null,
    int maxFailures = 10,
    TimeSpan? window = null)
{
    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly int _maxFailures = maxFailures;
    private readonly TimeSpan _window = window ?? TimeSpan.FromSeconds(60);
    private readonly object _gate = new();
    private readonly Dictionary<string, SourceState> _sources = new(StringComparer.Ordinal);

    public bool IsBlocked(string source, out int retryAfterSeconds)
    {
        lock (_gate)
        {
            retryAfterSeconds = 0;
            if (!_sources.TryGetValue(source, out var state) || state.BlockedUntil is null)
            {
                return false;
            }

            var now = _clock();
            if (state.BlockedUntil > now)
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((state.BlockedUntil.Value - now).TotalSeconds));
                return true;
            }

            _sources.Remove(source);
            return false;
        }
    }

    public bool RegisterFailure(string source)
    {
        lock (_gate)
        {
            var now = _clock();
            if (!_sources.TryGetValue(source, out var state))
            {
                state = new SourceState { FirstFailure = now };
                _sources[source] = state;
            }

            if (now - state.FirstFailure > _window)
            {
                state.Failures = 0;
                state.FirstFailure = now;
            }

            state.Failures++;
            if (state.Failures >= _maxFailures)
            {
                state.BlockedUntil = now + _window;
                return true;
            }

            return false;
        }
    }

    public void Reset(string source)
    {
        lock (_gate)
        {
            _sources.Remove(source);
        }
    }

    private sealed class SourceState
    {
        public int Failures;
        public DateTimeOffset FirstFailure;
        public DateTimeOffset? BlockedUntil;
    }
}
