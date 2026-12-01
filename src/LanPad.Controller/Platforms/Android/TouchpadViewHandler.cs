using Android.Content;
using Android.OS;
using Android.Views;
using LanPad.Controller.Controls;
using Microsoft.Maui.Handlers;

namespace LanPad.Controller.Platforms;

public sealed class TouchpadViewHandler : ViewHandler<TouchpadView, TouchpadNativeView>
{
    public static readonly IPropertyMapper<TouchpadView, TouchpadViewHandler> Mapper =
        new PropertyMapper<TouchpadView, TouchpadViewHandler>(ViewMapper);

    public TouchpadViewHandler() : base(Mapper)
    {
    }

    protected override TouchpadNativeView CreatePlatformView()
        => new(Context ?? throw new InvalidOperationException("Sin contexto Android."), VirtualView);
}

public sealed class TouchpadNativeView : global::Android.Views.View
{
    private readonly TouchpadView _view;
    private readonly TouchpadGestureEngine _engine;
    private readonly float _density;
    private readonly Vibrator? _vibrator;
    private readonly List<TouchpadPoint> _pointsBuffer = new(10);
    private Action? _pendingHold;

    public TouchpadNativeView(Context context, TouchpadView view) : base(context)
    {
        _view = view;
        _density = context.Resources?.DisplayMetrics?.Density ?? 1;
        _engine = new TouchpadGestureEngine(Emit);
        _vibrator = HapticsNative.GetVibrator(context);
        Focusable = true;
        Clickable = true;
        SetBackgroundColor(global::Android.Graphics.Color.Transparent);
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is null)
        {
            return false;
        }

        _engine.Sensitivity = _view.Sensitivity;
        _engine.Acceleration = _view.Acceleration;
        _engine.TapToPosition = _view.TapToPosition;
        _engine.SurfaceWidth = Width / _density;
        _engine.SurfaceHeight = Height / _density;

        var time = e.EventTime;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
            {
                var point = PointAt(e, 0);
                _engine.PointerDown(point.Id, point.X, point.Y, time);
                ScheduleHold();
                break;
            }
            case MotionEventActions.PointerDown:
            {
                var index = e.ActionIndex;
                var point = PointAt(e, index);
                _engine.PointerDown(point.Id, point.X, point.Y, time);
                CancelHold();
                break;
            }
            case MotionEventActions.Move:
            {
                _pointsBuffer.Clear();
                for (var i = 0; i < e.PointerCount; i++)
                {
                    _pointsBuffer.Add(PointAt(e, i));
                }

                _engine.PointerMoved(_pointsBuffer, time);
                break;
            }
            case MotionEventActions.PointerUp:
            {
                var index = e.ActionIndex;
                var point = PointAt(e, index);
                _engine.PointerUp(point.Id, point.X, point.Y, time, e.PointerCount - 1);
                CancelHold();
                break;
            }
            case MotionEventActions.Up:
            {
                var point = PointAt(e, 0);
                _engine.PointerUp(point.Id, point.X, point.Y, time, 0);
                CancelHold();
                break;
            }
            case MotionEventActions.Cancel:
                _engine.Cancel();
                CancelHold();
                break;
        }

        return true;
    }

    private TouchpadPoint PointAt(MotionEvent e, int index)
    {
        var id = e.GetPointerId(index);
        return new TouchpadPoint(id, e.GetX(index) / _density, e.GetY(index) / _density);
    }

    private void Emit(TouchpadAction action)
    {
        if (action.Kind == TouchpadActionKind.Haptic)
        {
            Vibrate();
        }
        else
        {
            _view.RaiseAction(action);
        }
    }

    private void ScheduleHold()
    {
        if (!_engine.SecondTapPending || _pendingHold is not null)
        {
            return;
        }

        _pendingHold = () =>
        {
            _pendingHold = null;
            if (_engine.SecondTapPending)
            {
                _engine.HoldElapsed(SystemClock.ElapsedRealtime());
            }
        };
        PostDelayed(_pendingHold, 145);
    }

    private void CancelHold()
    {
        if (_pendingHold is null)
        {
            return;
        }

        RemoveCallbacks(_pendingHold);
        _pendingHold = null;
    }

    private void Vibrate()
    {
        var intensity = _view.HapticIntensity;
        if (intensity <= 0 || _vibrator is null || !_vibrator.HasVibrator)
        {
            return;
        }

        var duration = intensity >= 1.5 ? 22L : 12L;
        var amplitude = (int)Math.Clamp(40 + (intensity * 70), 1, 255);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
        {
            _vibrator.Vibrate(VibrationEffect.CreateOneShot(duration, amplitude));
        }
        else
        {
#pragma warning disable CA1422
            _vibrator.Vibrate(duration);
#pragma warning restore CA1422
        }
    }
}


