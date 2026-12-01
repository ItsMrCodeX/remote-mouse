using Android.Content;
using Android.Views;
using LanPad.Controller.Controls;
using Microsoft.Maui.Handlers;

namespace LanPad.Controller.Platforms;

public sealed class ScrollRailViewHandler : ViewHandler<ScrollRailView, ScrollRailNativeView>
{
    public static readonly IPropertyMapper<ScrollRailView, ScrollRailViewHandler> Mapper =
        new PropertyMapper<ScrollRailView, ScrollRailViewHandler>(ViewMapper);

    public ScrollRailViewHandler() : base(Mapper)
    {
    }

    protected override ScrollRailNativeView CreatePlatformView()
        => new(Context ?? throw new InvalidOperationException("Sin contexto Android."), VirtualView);
}

public sealed class ScrollRailNativeView : global::Android.Views.View
{
    private const double StepDp = 40;

    private readonly ScrollRailView _view;
    private readonly float _density;
    private float _lastY;
    private double _accumulated;
    private bool _active;

    public ScrollRailNativeView(Context context, ScrollRailView view) : base(context)
    {
        _view = view;
        _density = context.Resources?.DisplayMetrics?.Density ?? 1;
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

        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _lastY = e.GetY();
                _accumulated = 0;
                SetActive(true);
                return true;
            case MotionEventActions.Move:
            {
                var y = e.GetY();
                _accumulated += (y - _lastY) / _density;
                _lastY = y;
                var steps = (int)(_accumulated / StepDp);
                if (steps != 0)
                {
                    _accumulated -= steps * StepDp;
                    _view.RaiseScrolled(steps);
                }

                return true;
            }
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                SetActive(false);
                return true;
            default:
                return true;
        }
    }

    private void SetActive(bool active)
    {
        if (_active == active)
        {
            return;
        }

        _active = active;
        _view.RaiseActiveChanged(active);
    }
}
