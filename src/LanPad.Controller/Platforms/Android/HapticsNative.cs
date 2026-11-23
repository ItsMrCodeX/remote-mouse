using Android.Content;
using Android.OS;

namespace LanPad.Controller.Platforms;

internal static class HapticsNative
{
    public static Vibrator? GetVibrator(Context context)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.S)
        {
#pragma warning disable CA1416
            var manager = context.GetSystemService(Context.VibratorManagerService) as VibratorManager;
            return manager?.DefaultVibrator;
#pragma warning restore CA1416
        }

#pragma warning disable CA1422
        return context.GetSystemService(Context.VibratorService) as Vibrator;
#pragma warning restore CA1422
    }
}

