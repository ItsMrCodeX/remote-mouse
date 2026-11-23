namespace LanPad.Protocol.Diagnostics;

public sealed record LatencySnapshot(
    double? CurrentMs,
    double P50Ms,
    double P95Ms,
    long PingsSent,
    long PongsReceived,
    double LossRatio)
{
    public string LossPercent => $"{LossRatio * 100:0.0} %";
}

public sealed class LatencyTracker(int capacity = 300)
{
    private readonly Queue<double> _samples = new(capacity);
    private readonly object _gate = new();
    private double? _current;
    private long _pingsSent;
    private long _pongsReceived;

    public void PingSent()
    {
        lock (_gate)
        {
            _pingsSent++;
        }
    }

    public void PongReceived(double rttMs)
    {
        if (rttMs < 0 || double.IsNaN(rttMs) || double.IsInfinity(rttMs))
        {
            return;
        }

        lock (_gate)
        {
            _pongsReceived++;
            _current = rttMs;
            _samples.Enqueue(rttMs);
            while (_samples.Count > capacity)
            {
                _samples.Dequeue();
            }
        }
    }

    public LatencySnapshot Snapshot()
    {
        lock (_gate)
        {
            var ordered = _samples.OrderBy(v => v).ToArray();
            var loss = _pingsSent == 0 ? 0 : Math.Clamp(1 - ((double)_pongsReceived / _pingsSent), 0, 1);
            return new LatencySnapshot(
                _current,
                Percentile(ordered, 0.50),
                Percentile(ordered, 0.95),
                _pingsSent,
                _pongsReceived,
                loss);
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _samples.Clear();
            _current = null;
            _pingsSent = 0;
            _pongsReceived = 0;
        }
    }

    private static double Percentile(double[] ordered, double percentile)
    {
        if (ordered.Length == 0)
        {
            return 0;
        }

        var rank = (int)Math.Ceiling(percentile * ordered.Length);
        return ordered[Math.Clamp(rank - 1, 0, ordered.Length - 1)];
    }
}
