using LanPad.Receiver.Services;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using WinRT.Interop;

namespace LanPad.Receiver;

public sealed class App : Application
{
    private readonly ReceiverHost _host;
    private readonly SingleInstance _singleInstance;
    private readonly IServiceProvider _services;

    private Window? _window;
    private SettingsPage? _page;
    private AppWindow? _appWindow;
    private TrayIcon? _tray;
    private bool _windowReady;
    private bool _exitRequested;

    public App(ReceiverHost host, SingleInstance singleInstance, IServiceProvider services)
    {
        _host = host;
        _singleInstance = singleInstance;
        _services = services;
        UserAppTheme = AppTheme.Unspecified;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        _page = _services.GetRequiredService<SettingsPage>();
        _window = new Window(_page) { Title = "LanPad" };
        _window.HandlerChanged += (_, _) =>
        {
            if (_window.Handler?.PlatformView is Microsoft.UI.Xaml.Window)
            {
                InitializeWindow();
            }
        };
        return _window;
    }

    private void InitializeWindow()
    {
        if (_windowReady || _window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window nativeWindow)
        {
            return;
        }

        _windowReady = true;
        _appWindow = AppWindow.GetFromWindowId(
            Microsoft.UI.Win32Interop.GetWindowIdFromWindow(WindowNative.GetWindowHandle(nativeWindow)));
        _appWindow.Resize(new SizeInt32(1280, 840));
        StyleTitleBar();
        _appWindow.Closing += OnWindowClosing;

        _tray = new TrayIcon(
            "LanPad — receptor",
            ShowSettings,
            () => _ = CopyAddressAsync(),
            () => _ = RestartAsync(),
            () => _ = ExitAsync());

        _host.ShowSettingsRequested += ShowSettings;
        _host.PairingRequested += challenge =>
        {
            _tray?.ShowBalloon("Emparejamiento", $"PIN {challenge.Pin}. Caduca en {challenge.ExpiresInSeconds / 60} min.");
            ShowSettings();
        };
        _host.Changed += UpdateTray;
        _singleInstance.ShowSettingsRequested += ShowSettings;
        _singleInstance.Listen();

        HideSettings();
        _ = StartHostAsync();
    }

    private async Task StartHostAsync()
    {
        try
        {
            await _host.InitializeAsync();
            await _host.StartAsync();
            UpdateTray();
            if (_host.IsFirstRun || _host.LastError is not null)
            {
                ShowSettings();
            }
            else
            {
                HideSettings();
            }
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon("LanPad no arrancó", ex.Message);
            ShowSettings();
        }
    }

    private void ShowSettings()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_appWindow is null || _window?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window nativeWindow)
            {
                return;
            }

            _appWindow.Show();
            nativeWindow.Activate();
            SetForegroundWindow(WindowNative.GetWindowHandle(nativeWindow));
            _page?.RequestRefresh();
        });
    }

    private void HideSettings()
    {
        MainThread.BeginInvokeOnMainThread(() => _appWindow?.Hide());
    }

    private void OnWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exitRequested)
        {
            return;
        }

        args.Cancel = true;
        sender.Hide();
    }

    private void StyleTitleBar()
    {
        if (_appWindow is null || !AppWindowTitleBar.IsCustomizationSupported())
        {
            return;
        }

        var bar = _appWindow.TitleBar;
        var background = global::Windows.UI.Color.FromArgb(0xFF, 0x0B, 0x11, 0x14);
        var foreground = global::Windows.UI.Color.FromArgb(0xFF, 0xE8, 0xEF, 0xEA);
        bar.BackgroundColor = background;
        bar.InactiveBackgroundColor = background;
        bar.ForegroundColor = foreground;
        bar.InactiveForegroundColor = foreground;
        bar.ButtonBackgroundColor = background;
        bar.ButtonInactiveBackgroundColor = background;
        bar.ButtonForegroundColor = foreground;
        bar.ButtonInactiveForegroundColor = foreground;
        bar.ButtonHoverBackgroundColor = global::Windows.UI.Color.FromArgb(0xFF, 0x19, 0x28, 0x2E);
        bar.ButtonHoverForegroundColor = foreground;
        bar.ButtonPressedBackgroundColor = global::Windows.UI.Color.FromArgb(0xFF, 0x24, 0x36, 0x3D);
        bar.ButtonPressedForegroundColor = foreground;
    }

    private async Task CopyAddressAsync()
    {
        var text = _host.PrimaryEndpoint;
        if (_host.PrimaryAddress is null)
        {
            _tray?.ShowBalloon("Sin red", "No hay ninguna IPv4 local utilizable.");
            return;
        }

        await Clipboard.Default.SetTextAsync(text);
        _tray?.ShowBalloon("Dirección copiada", text);
    }

    private async Task RestartAsync()
    {
        try
        {
            await _host.RestartAsync();
            _tray?.ShowBalloon("LanPad", "Conexiones reiniciadas.");
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon("No se pudo reiniciar", ex.Message);
        }
    }

    private async Task ExitAsync()
    {
        if (_exitRequested)
        {
            return;
        }

        _exitRequested = true;
        _tray?.Dispose();
        _tray = null;
        try
        {
            await _host.StopAsync();
        }
        catch (Exception)
        {
        }

        Microsoft.UI.Xaml.Application.Current.Exit();
    }

    private void UpdateTray()
    {
        if (_tray is null)
        {
            return;
        }

        var status = _host.ServerStatus;
        var text = status.ActiveDeviceName is not null
            ? $"LanPad — {status.ActiveDeviceName} conectado"
            : "LanPad — esperando conexión";
        _tray.UpdateTooltip(text);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
}

