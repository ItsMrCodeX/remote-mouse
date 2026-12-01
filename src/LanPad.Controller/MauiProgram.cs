using Android.Content.PM;
using LanPad.Controller.Controls;
using LanPad.Controller.Platforms;
using LanPad.Controller.Services;
using LanPad.Protocol.Network;
using Microsoft.Extensions.Logging;
using ZXing.Net.Maui.Controls;

namespace LanPad.Controller;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseBarcodeReader()
            .ConfigureMauiHandlers(handlers =>
            {
                handlers.AddHandler<TouchpadView, TouchpadViewHandler>();
                handlers.AddHandler<ScrollRailView, ScrollRailViewHandler>();
                Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("LanPadField", (handler, _) =>
                    handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(FieldTint()));
                Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("LanPadField", (handler, _) =>
                    handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(FieldTint()));
            })
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("MaterialSymbolsRounded-LanPad.ttf", "MaterialSymbolsRounded");
            });

        builder.Services.AddSingleton<NetworkInventory>();
        builder.Services.AddSingleton<ControllerSettingsStore>();
        builder.Services.AddSingleton<ISecretVault, KeystoreSecretVault>();
        builder.Services.AddSingleton<KnownDeviceStore>();
        builder.Services.AddSingleton<AndroidNetworkBinder>();
        builder.Services.AddSingleton<DiscoveryService>();
        builder.Services.AddSingleton<SessionDiagnostics>();
        builder.Services.AddSingleton<HapticsService>();
        builder.Services.AddSingleton<ConnectionPage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    private static Android.Graphics.Color FieldTint()
    {
        var dark = Application.Current?.RequestedTheme == AppTheme.Dark
            || Application.Current?.PlatformAppTheme == AppTheme.Dark;
        return Android.Graphics.Color.ParseColor(dark ? "#B6F36B" : "#466B1F");
    }
}

