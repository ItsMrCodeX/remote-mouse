using LanPad.Protocol.Network;
using LanPad.Receiver.Services;
using Microsoft.Extensions.Logging;
using ZXing.Net.Maui.Controls;

namespace LanPad.Receiver;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var singleInstance = new SingleInstance();
        if (!singleInstance.TryAcquire())
        {
            Environment.Exit(0);
            throw new InvalidOperationException("LanPad ya está en ejecución.");
        }

        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseBarcodeReader()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("MaterialSymbolsRounded-LanPad.ttf", "MaterialSymbolsRounded");
            });

        builder.Services.AddSingleton(singleInstance);
        builder.Services.AddSingleton<SettingsStore>();
        builder.Services.AddSingleton<HostIdentityStore>();
        builder.Services.AddSingleton<ISecretProtector, DpapiSecretProtector>();
        builder.Services.AddSingleton<DpapiDeviceStore>();
        builder.Services.AddSingleton<AppLauncher>();
        builder.Services.AddSingleton<PowerActions>();
        builder.Services.AddSingleton<WindowsClipboard>();
        builder.Services.AddSingleton<WindowsInputSink>();
        builder.Services.AddSingleton<FirewallInspector>();
        builder.Services.AddSingleton<NetworkInventory>();
        builder.Services.AddSingleton<ReceiverHost>();
        builder.Services.AddSingleton<SettingsPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}

