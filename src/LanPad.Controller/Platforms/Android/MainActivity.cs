using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;

namespace LanPad.Controller.Platforms;

[Activity(
    Theme = "@style/Maui.SplashTheme",
    MainLauncher = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode
        | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density,
    WindowSoftInputMode = SoftInput.AdjustResize)]
public class MainActivity : MauiAppCompatActivity
{
    public static event Action? Resumed;

    public static event Action? Paused;

    protected override void OnResume()
    {
        base.OnResume();
        Resumed?.Invoke();
    }

    protected override void OnPause()
    {
        ScreenKeeper.Set(false);
        Paused?.Invoke();
        base.OnPause();
    }
}

