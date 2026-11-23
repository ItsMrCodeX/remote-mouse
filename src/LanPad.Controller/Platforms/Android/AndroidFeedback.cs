using Android.OS;
using Android.Views;
using LanPad.Controller.Services;

namespace LanPad.Controller.Platforms;

public static class ScreenKeeper
{
    public static void Set(bool keepOn)
    {
        var activity = Platform.CurrentActivity;
        if (activity?.Window is null)
        {
            return;
        }

        if (keepOn)
        {
            activity.Window.AddFlags(WindowManagerFlags.KeepScreenOn);
        }
        else
        {
            activity.Window.ClearFlags(WindowManagerFlags.KeepScreenOn);
        }
    }
}

public sealed class HapticsService(ControllerSettingsStore settings)
{
    public void Tap()
    {
        var intensity = settings.Current.Haptics;
        if (intensity <= 0)
        {
            return;
        }

        try
        {
            var activity = Platform.CurrentActivity;
            var vibrator = activity is null ? null : HapticsNative.GetVibrator(activity);
            if (vibrator is null || !vibrator.HasVibrator)
            {
                return;
            }

            var duration = intensity >= 1.5 ? 22L : 12L;
            var amplitude = (int)Math.Clamp(40 + (intensity * 70), 1, 255);
            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                vibrator.Vibrate(VibrationEffect.CreateOneShot(duration, amplitude));
            }
        }
        catch (Exception)
        {
        }
    }
}

