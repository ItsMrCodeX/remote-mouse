using Android.Content;
using Android.Net;
using Android.Net.Wifi;
using Microsoft.Maui.ApplicationModel;

namespace LanPad.Controller.Platforms;

/// <summary>
/// Fija el proceso a la red Wi-Fi o Ethernet antes de abrir sockets. No usa
/// ActiveNetwork: con una Wi-Fi sin internet Android elegiría los datos móviles.
/// </summary>
public sealed class AndroidNetworkBinder : IDisposable
{
    private readonly ConnectivityManager _connectivity;
    private readonly WifiManager? _wifi;
    private readonly Callback _callback;
    private readonly List<Network> _networks = [];
    private NetworkCapabilities? _currentCapabilities;
    private bool _disposed;

    public AndroidNetworkBinder()
    {
        var context = global::Android.App.Application.Context;
        _connectivity = (ConnectivityManager)context.GetSystemService(Context.ConnectivityService)!;
        _wifi = context.GetSystemService(Context.WifiService) as WifiManager;
        _callback = new Callback(this);
    }

    public event Action? Changed;

    public Network? CurrentNetwork { get; private set; }

    public bool HasInternet => _currentCapabilities?.HasCapability(NetCapability.Internet) == true;

    public bool HasLocalNetwork => CurrentNetwork is not null;

    public bool WifiWithoutInternet => HasLocalNetwork && !HasInternet;

    public string TransportLabel
    {
        get
        {
            if (_currentCapabilities is null)
            {
                return "sin red local";
            }

            if (_currentCapabilities.HasTransport(TransportType.Ethernet))
            {
                return "Ethernet";
            }

            if (_currentCapabilities.HasTransport(TransportType.Wifi))
            {
                return "Wi-Fi";
            }

            return "red local";
        }
    }

    public string? InterfaceName
    {
        get
        {
            if (CurrentNetwork is null)
            {
                return null;
            }

            try
            {
                return _connectivity.GetLinkProperties(CurrentNetwork)?.InterfaceName;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        var request = new NetworkRequest.Builder()
            .AddTransportType(TransportType.Wifi)!
            .AddTransportType(TransportType.Ethernet)!
            .Build();
        _connectivity.RegisterNetworkCallback(request!, _callback);
    }

    public IDisposable AcquireMulticastLock()
    {
        if (_wifi is null)
        {
            return new EmptyDisposable();
        }

        var multicast = _wifi.CreateMulticastLock("LanPadDiscovery");
        if (multicast is null)
        {
            return new EmptyDisposable();
        }

        multicast.SetReferenceCounted(false);
        multicast.Acquire();
        return new LockReleaser(multicast);
    }

    public void NotifyResumed() => Changed?.Invoke();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _connectivity.UnregisterNetworkCallback(_callback);
            _connectivity.BindProcessToNetwork(null);
        }
        catch (Exception)
        {
        }
    }

    private void OnAvailable(Network network)
    {
        if (!_networks.Contains(network))
        {
            _networks.Add(network);
        }

        if (CurrentNetwork is null)
        {
            Bind(network);
        }
    }

    private void OnLost(Network network)
    {
        _networks.Remove(network);
        if (CurrentNetwork is null || !CurrentNetwork.Equals(network))
        {
            return;
        }

        CurrentNetwork = null;
        _currentCapabilities = null;
        _connectivity.BindProcessToNetwork(null);
        var replacement = _networks.FirstOrDefault();
        if (replacement is not null)
        {
            Bind(replacement);
        }

        NotifyChanged();
    }

    private void OnCapabilities(Network network, NetworkCapabilities capabilities)
    {
        if (CurrentNetwork is not null && CurrentNetwork.Equals(network))
        {
            _currentCapabilities = capabilities;
            NotifyChanged();
        }
    }

    private void Bind(Network network)
    {
        var bound = _connectivity.BindProcessToNetwork(network);
        if (!bound)
        {
            return;
        }

        CurrentNetwork = network;
        _currentCapabilities = _connectivity.GetNetworkCapabilities(network);
        NotifyChanged();
    }

    private void NotifyChanged()
        => MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());

    private sealed class Callback(AndroidNetworkBinder owner) : ConnectivityManager.NetworkCallback
    {
        public override void OnAvailable(Network network) => owner.OnAvailable(network);

        public override void OnLost(Network network) => owner.OnLost(network);

        public override void OnCapabilitiesChanged(Network network, NetworkCapabilities capabilities)
            => owner.OnCapabilities(network, capabilities);
    }

    private sealed class LockReleaser(WifiManager.MulticastLock multicast) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                if (multicast.IsHeld)
                {
                    multicast.Release();
                }
            }
            catch (Exception)
            {
            }
        }
    }

    private sealed class EmptyDisposable : IDisposable
    {
        public void Dispose()
        {
        }
    }
}


