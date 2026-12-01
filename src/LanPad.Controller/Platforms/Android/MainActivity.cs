using Android.App;
using Android.Content.PM;
using Android.Content.Res;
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

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        SystemBars.Apply(IsDark());
    }

    protected override void OnResume()
    {
        base.OnResume();
        SystemBars.Apply(IsDark());
        Resumed?.Invoke();
    }

    protected override void OnPause()
    {
        ScreenKeeper.Set(false);
        Paused?.Invoke();
        base.OnPause();
    }

    public override void OnConfigurationChanged(Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        SystemBars.Apply((newConfig.UiMode & UiMode.NightMask) == UiMode.NightYes);
    }

    private static bool IsDark()
        => (Android.App.Application.Context.Resources?.Configuration?.UiMode & UiMode.NightMask) == UiMode.NightYes;
}

