namespace LanPad.Controller.Controls;

public enum TouchpadActionKind
{
    Move,
    Click,
    RightClick,
    Scroll,
    DragStart,
    DragEnd,
    Zoom,
    AbsoluteTap,
    Haptic
}

public readonly record struct TouchpadAction(
    TouchpadActionKind Kind,
    double X = 0,
    double Y = 0,
    double Value = 0);

/// <summary>
/// Máquina de gestos sin dependencias de Android. Recibe puntos en dp y tiempos
/// monótonos del MotionEvent. Un dedo mueve; tap clic; dos dedos scroll o pinza;
/// doble tap mantenido arrastra.
/// </summary>
public sealed class TouchpadGestureEngine
{
    private const double TapMoveLimit = 12;
    private const long TapTimeLimitMs = 220;
    private const long DoubleTapLimitMs = 300;
    private const double DoubleTapDistance = 24;
    private const long DragHoldMs = 140;
    private const double ScrollStepDp = 80;
    private const double PinchStartRatio = 0.12;

    private readonly Action<TouchpadAction> _emit;
    private readonly Dictionary<int, PointF> _points = [];
    private readonly object _gate = new();

    private long _downTime;
    private long _lastMoveTime;
    private double _downX;
    private double _downY;
    private double _lastX;
    private double _lastY;
    private double _totalMove;
    private bool _twoFinger;
    private bool _suppressSingle;
    private bool _pinch;
    private bool _scrollSent;
    private double _spanStart;
    private double _lastSpan;
    private double _lastCentroidX;
    private double _lastCentroidY;
    private double _twoStartX;
    private double _twoStartY;
    private double _scrollX;
    private double _scrollY;
    private double _zoomAccum;
    private long _twoStartTime;
    private double _twoMove;

    private long _lastTapTime = long.MinValue;
    private double _lastTapX;
    private double _lastTapY;
    private bool _secondTapPossible;
    private bool _secondTapHeld;
    private bool _dragging;
    private bool _wasSecondTap;

    public TouchpadGestureEngine(Action<TouchpadAction> emit)
    {
        _emit = emit;
    }

    public double Sensitivity { get; set; } = 1.0;

    public double Acceleration { get; set; } = 1.0;

    public bool TapToPosition { get; set; }

    public double SurfaceWidth { get; set; }

    public double SurfaceHeight { get; set; }

    public bool SecondTapPending
    {
        get
        {
            lock (_gate)
            {
                return _secondTapPossible && !_secondTapHeld && !_dragging && _points.Count == 1;
            }
        }
    }

    public void PointerDown(int id, double x, double y, long timeMs)
    {
        lock (_gate)
        {
            _points[id] = new PointF(x, y);
            if (_points.Count == 1)
            {
                _downTime = timeMs;
                _lastMoveTime = timeMs;
                _downX = x;
                _downY = y;
                _lastX = x;
                _lastY = y;
                _totalMove = 0;
                _dragging = false;
                _suppressSingle = false;
                _secondTapHeld = false;
                _wasSecondTap = !TapToPosition
                    && timeMs - _lastTapTime <= DoubleTapLimitMs
                    && Distance(x, y, _lastTapX, _lastTapY) <= DoubleTapDistance;
                _secondTapPossible = _wasSecondTap;
            }
            else if (_points.Count == 2)
            {
                if (_dragging)
                {
                    _dragging = false;
                    _emit(new TouchpadAction(TouchpadActionKind.DragEnd));
                }

                _twoFinger = true;
                _secondTapPossible = false;
                _scrollSent = false;
                _pinch = false;
                _scrollX = 0;
                _scrollY = 0;
                _zoomAccum = 0;
                _twoStartTime = timeMs;
                _twoMove = 0;
                ComputeCentroid(out _lastCentroidX, out _lastCentroidY, out _lastSpan);
                _twoStartX = _lastCentroidX;
                _twoStartY = _lastCentroidY;
                _spanStart = Math.Max(1, _lastSpan);
            }
        }
    }

    public void PointerMoved(IReadOnlyList<TouchpadPoint> points, long timeMs)
    {
        lock (_gate)
        {
            foreach (var point in points)
            {
                _points[point.Id] = new PointF(point.X, point.Y);
            }

            if (_points.Count == 1 && !_twoFinger && !_suppressSingle)
            {
                var point = _points.Values.First();
                MoveSingle(point.X, point.Y, timeMs);
            }
            else if (_points.Count >= 2 && _twoFinger)
            {
                MoveTwo();
            }
        }
    }

    public void PointerUp(int id, double x, double y, long timeMs, int remainingPointers)
    {
        lock (_gate)
        {
            _points[id] = new PointF(x, y);
            if (_twoFinger)
            {
                ComputeCentroid(out var cx, out var cy, out _);
                _twoMove = Math.Max(_twoMove, Distance(cx, cy, _twoStartX, _twoStartY));
                if (remainingPointers <= 1)
                {
                    if (!_scrollSent && !_pinch && !_dragging
                        && timeMs - _twoStartTime <= TapTimeLimitMs && _twoMove <= TapMoveLimit)
                    {
                        Click("right", timeMs, x, y);
                    }

                    _twoFinger = false;
                    _suppressSingle = remainingPointers == 1;
                }

                _points.Remove(id);
                if (remainingPointers == 0)
                {
                    ResetAfterGesture();
                }

                return;
            }

            _points.Remove(id);
            if (_suppressSingle)
            {
                if (remainingPointers == 0)
                {
                    ResetAfterGesture();
                }

                return;
            }

            if (_dragging)
            {
                _dragging = false;
                _emit(new TouchpadAction(TouchpadActionKind.DragEnd));
                ResetAfterGesture();
                return;
            }

            if (TapToPosition && _totalMove <= TapMoveLimit && timeMs - _downTime <= TapTimeLimitMs
                && SurfaceWidth > 0 && SurfaceHeight > 0)
            {
                _emit(new TouchpadAction(
                    TouchpadActionKind.AbsoluteTap,
                    Math.Clamp(x / SurfaceWidth, 0, 1),
                    Math.Clamp(y / SurfaceHeight, 0, 1)));
                _emit(new TouchpadAction(TouchpadActionKind.Haptic));
                ResetAfterGesture();
                return;
            }

            if (timeMs - _downTime <= TapTimeLimitMs && _totalMove <= TapMoveLimit)
            {
                Click("left", timeMs, x, y);
            }

            ResetAfterGesture();
        }
    }

    public void HoldElapsed(long timeMs)
    {
        lock (_gate)
        {
            if (!_secondTapPossible || _secondTapHeld || _dragging || _points.Count != 1)
            {
                return;
            }

            if (timeMs - _downTime < DragHoldMs || _totalMove > TapMoveLimit)
            {
                return;
            }

            _secondTapHeld = true;
            _dragging = true;
            _emit(new TouchpadAction(TouchpadActionKind.DragStart));
            _emit(new TouchpadAction(TouchpadActionKind.Haptic));
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            if (_dragging)
            {
                _dragging = false;
                _emit(new TouchpadAction(TouchpadActionKind.DragEnd));
            }

            _points.Clear();
            ResetAfterGesture();
        }
    }

    private void MoveSingle(double x, double y, long timeMs)
    {
        var dx = x - _lastX;
        var dy = y - _lastY;
        var elapsed = Math.Max(1, timeMs - _lastMoveTime);
        _lastX = x;
        _lastY = y;
        _lastMoveTime = timeMs;
        _totalMove += Math.Abs(dx) + Math.Abs(dy);

        if (_totalMove > TapMoveLimit)
        {
            _secondTapPossible = false;
        }

        if (_dragging)
        {
            _emit(new TouchpadAction(TouchpadActionKind.Move, dx, dy));
            return;
        }

        var speed = Math.Sqrt((dx * dx) + (dy * dy)) * 1000 / elapsed;
        var gain = Math.Clamp(1 + (speed / 1200.0) * Acceleration, 1, 3.5);
        _emit(new TouchpadAction(TouchpadActionKind.Move, dx * gain * Sensitivity, dy * gain * Sensitivity));
    }

    private void MoveTwo()
    {
        ComputeCentroid(out var cx, out var cy, out var span);
        var dx = cx - _lastCentroidX;
        var dy = cy - _lastCentroidY;
        var ratio = span / Math.Max(1, _spanStart);

        if (!_pinch && !_scrollSent && Math.Abs(ratio - 1) > PinchStartRatio)
        {
            _pinch = true;
            _lastSpan = span;
        }

        if (_pinch)
        {
            var delta = (span - _lastSpan) / Math.Max(1, _lastSpan);
            _zoomAccum += delta * 10;
            if (Math.Abs(_zoomAccum) >= 1)
            {
                var notches = (int)Math.Truncate(_zoomAccum);
                _zoomAccum -= notches;
                _emit(new TouchpadAction(TouchpadActionKind.Zoom, Value: notches));
            }
        }
        else
        {
            _scrollX += dx / ScrollStepDp;
            _scrollY += dy / ScrollStepDp;
            if (Math.Abs(_scrollX) >= 0.25 || Math.Abs(_scrollY) >= 0.25)
            {
                _scrollSent = true;
                _emit(new TouchpadAction(TouchpadActionKind.Scroll, _scrollX, _scrollY));
                _scrollX = 0;
                _scrollY = 0;
            }
        }

        _lastCentroidX = cx;
        _lastCentroidY = cy;
        _lastSpan = span;
        _twoMove = Math.Max(_twoMove, Distance(cx, cy, _twoStartX, _twoStartY));
    }

    private void Click(string button, long timeMs, double x, double y)
    {
        _emit(new TouchpadAction(button == "right" ? TouchpadActionKind.RightClick : TouchpadActionKind.Click));
        _emit(new TouchpadAction(TouchpadActionKind.Haptic));
        if (button == "left")
        {
            if (_wasSecondTap)
            {
                _lastTapTime = long.MinValue;
            }
            else
            {
                _lastTapTime = timeMs;
                _lastTapX = x;
                _lastTapY = y;
            }
        }

        _secondTapPossible = false;
    }

    private void ResetAfterGesture()
    {
        _secondTapPossible = false;
        _secondTapHeld = false;
        _wasSecondTap = false;
        _dragging = false;
        _twoFinger = false;
        _suppressSingle = false;
        _totalMove = 0;
        _scrollX = 0;
        _scrollY = 0;
        _zoomAccum = 0;
        _points.Clear();
    }

    private void ComputeCentroid(out double x, out double y, out double span)
    {
        x = 0;
        y = 0;
        span = 0;
        if (_points.Count == 0)
        {
            return;
        }

        foreach (var point in _points.Values)
        {
            x += point.X;
            y += point.Y;
        }

        x /= _points.Count;
        y /= _points.Count;

        if (_points.Count >= 2)
        {
            var first = _points.Values.First();
            var second = _points.Values.Skip(1).First();
            span = Distance(first.X, first.Y, second.X, second.Y);
        }
    }

    private static double Distance(double x1, double y1, double x2, double y2)
        => Math.Sqrt(((x1 - x2) * (x1 - x2)) + ((y1 - y2) * (y1 - y2)));

    private readonly record struct PointF(double X, double Y);
}

public readonly record struct TouchpadPoint(int Id, double X, double Y);
