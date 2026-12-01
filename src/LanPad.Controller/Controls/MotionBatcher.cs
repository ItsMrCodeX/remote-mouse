using System.Diagnostics;

namespace LanPad.Controller.Controls;

/// <summary>
/// Acumula deltas y despierta al bucle de envío. Si el envío anterior sigue en curso,
/// los movimientos se suman y salen juntos en cuanto la red queda libre.
/// </summary>
public sealed class MotionBatcher
{
    private readonly object _gate = new();
    private readonly SemaphoreSlim _signal = new(0, 1);
    private double _dx;
    private double _dy;
    private long _firstAddTicks;
    private int _pending;

    public double LastWaitMs { get; private set; }

    public void Add(double dx, double dy)
    {
        lock (_gate)
        {
            if (_pending == 0)
            {
                _firstAddTicks = Stopwatch.GetTimestamp();
            }

            _pending++;
            _dx += dx;
            _dy += dy;
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
    }

    public async Task WaitAsync(CancellationToken cancellationToken)
        => await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);

    public (double Dx, double Dy)? Take()
    {
        lock (_gate)
        {
            LastWaitMs = _pending > 0 ? Stopwatch.GetElapsedTime(_firstAddTicks).TotalMilliseconds : 0;
            _pending = 0;
            if (Math.Abs(_dx) < 0.01 && Math.Abs(_dy) < 0.01)
            {
                _dx = 0;
                _dy = 0;
                return null;
            }

            var result = (_dx, _dy);
            _dx = 0;
            _dy = 0;
            return result;
        }
    }
}
