namespace LanPad.Controller.Controls;

public sealed class TouchpadView : View
{
    public event EventHandler<TouchpadAction>? ActionGenerated;

    public double Sensitivity { get; set; } = 1.0;

    public double Acceleration { get; set; } = 1.0;

    public double HapticIntensity { get; set; } = 1.0;

    public bool TapToPosition { get; set; }

    internal void RaiseAction(TouchpadAction action)
        => ActionGenerated?.Invoke(this, action);
}
