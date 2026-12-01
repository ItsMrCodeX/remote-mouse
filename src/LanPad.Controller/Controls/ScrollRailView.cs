namespace LanPad.Controller.Controls;

public sealed class ScrollRailView : View
{
    public event EventHandler<ScrollRailEventArgs>? Scrolled;

    public event EventHandler<bool>? ActiveChanged;

    internal void RaiseScrolled(int steps)
        => Scrolled?.Invoke(this, new ScrollRailEventArgs(steps));

    internal void RaiseActiveChanged(bool active)
        => ActiveChanged?.Invoke(this, active);
}

public sealed class ScrollRailEventArgs(int steps) : EventArgs
{
    public int Steps { get; } = steps;
}
