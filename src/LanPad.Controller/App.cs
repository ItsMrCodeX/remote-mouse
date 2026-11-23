namespace LanPad.Controller;

public sealed class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        _services = services;
        UserAppTheme = AppTheme.Unspecified;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var connection = _services.GetRequiredService<ConnectionPage>();
        NavigationPage.SetHasNavigationBar(connection, false);
        var navigation = new NavigationPage(connection);
        navigation.BarBackgroundColor = Color.FromArgb("#10161C");
        navigation.BarTextColor = Colors.White;
        return new Window(navigation) { Title = "LanPad" };
    }
}
