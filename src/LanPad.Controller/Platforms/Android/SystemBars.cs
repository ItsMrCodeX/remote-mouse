using AndroidX.Core.View;

namespace LanPad.Controller.Platforms;

public static class SystemBars
{
    public static void Apply(bool dark)
    {
        var activity = Platform.CurrentActivity;
        var window = activity?.Window;
        if (window is null)
        {
            return;
        }

        var controller = WindowCompat.GetInsetsController(window, window.DecorView);
        if (controller is null)
        {
            return;
        }

        controller.AppearanceLightStatusBars = !dark;
        controller.AppearanceLightNavigationBars = !dark;
    }
}
