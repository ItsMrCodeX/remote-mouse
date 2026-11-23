namespace LanPad.Controller.Controls;

/// <summary>
/// Acumula deltas entre ticks. El bucle de envío llama a Take una vez cada 9 ms
/// y manda como máximo un frame de movimiento por tick.
/// </summary>
public sealed class MotionBatcher
{
    private readonly object _gate = new();
    private double _dx;
    private double _dy;

    public void Add(double dx, double dy)
    {
        lock (_gate)
        {
            _dx += dx;
            _dy += dy;
        }
    }

    public (double Dx, double Dy)? Take()
    {
        lock (_gate)
        {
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
