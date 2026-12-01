using Android.Content;
using Android.Net.Wifi;

namespace LanPad.Controller.Platforms;

/// <summary>
/// Mantiene la radio Wi-Fi en alto rendimiento mientras hay una sesión activa.
/// Evita los picos de latencia que introduce el ahorro de energía.
/// </summary>
public static class WifiLowLatency
{
    private static WifiManager.WifiLock? _lock;
    private static bool _enabled;

    public static void Set(bool enabled)
    {
        if (enabled == _enabled)
        {
            return;
        }

        _enabled = enabled;
        var context = global::Android.App.Application.Context;
        var wifi = context.GetSystemService(Context.WifiService) as WifiManager;
        if (wifi is null)
        {
            return;
        }

        if (enabled)
        {
            _lock ??= wifi.CreateWifiLock(Android.Net.WifiMode.FullHighPerf, "LanPad:low-latency");
            if (_lock is null)
            {
                return;
            }

            _lock.SetReferenceCounted(false);
            if (!_lock.IsHeld)
            {
                _lock.Acquire();
            }
        }
        else if (_lock?.IsHeld == true)
        {
            _lock.Release();
        }
    }
}
