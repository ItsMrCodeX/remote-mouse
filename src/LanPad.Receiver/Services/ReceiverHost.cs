using LanPad.Protocol.Diagnostics;
using LanPad.Protocol.Discovery;
using LanPad.Protocol.Network;
using LanPad.Protocol.Security;
using LanPad.Protocol.Server;
using Microsoft.Maui.ApplicationModel;
using NetworkAddressInfo = LanPad.Protocol.Network.NetworkAddressInfo;

namespace LanPad.Receiver.Services;

/// <summary>
/// Une servidor, descubrimiento, ajustes y diagnóstico. La página solo lee y llama.
/// </summary>
public sealed class ReceiverHost : IAsyncDisposable
{
    public const int TcpPort = 47820;

    static ReceiverHost()
    {
        ProtocolTrace.Sink = message => Log($"[trace] {message}");
    }

    public static void Trace(string message) => Log($"[trace] {message}");

    private readonly SettingsStore _settingsStore;
    private readonly HostIdentityStore _identityStore;
    private readonly DpapiDeviceStore _deviceStore;
    private readonly WindowsInputSink _sink;
    private readonly FirewallInspector _firewall;
    private readonly NetworkInventory _inventory;
    private readonly NetworkMonitor _networkMonitor = new();
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly SemaphoreSlim _changeGate = new(1, 1);
    private readonly object _settingsGate = new();

    private RemoteControlServer? _server;
    private DiscoveryResponder? _discovery;
    private CancellationTokenSource? _discoveryCts;
    private Task? _discoveryTask;
    private IReadOnlyList<NetworkAddressInfo> _addresses = [];
    private IReadOnlyList<FirewallProfileInfo> _firewalls = [];
    private ReceiverSettings _settings = new();
    private bool _hasPairedDevices;
    private bool _publicFirewall;
    private string? _lastError;
    private string? _firewallError;
    private string? _discoveryError;
    private bool _initialized;

    public ReceiverHost(
        SettingsStore settingsStore,
        HostIdentityStore identityStore,
        DpapiDeviceStore deviceStore,
        WindowsInputSink sink,
        FirewallInspector firewall,
        NetworkInventory inventory)
    {
        _settingsStore = settingsStore;
        _identityStore = identityStore;
        _deviceStore = deviceStore;
        _sink = sink;
        _firewall = firewall;
        _inventory = inventory;
        Pairing = new PairingManager();
        _networkMonitor.Changed += () => _ = HandleNetworkChangedAsync();
    }

    public event Action? Changed;

    public event Action<PairingChallenge>? PairingRequested;

    public event Action? PairingClosed;

    public event Action? ShowSettingsRequested;

    public PairingManager Pairing { get; }

    public HostIdentity? Identity { get; private set; }

    public bool IsFirstRun { get; private set; }

    public bool IsRunning => _server?.IsRunning == true;

    public IReadOnlyList<NetworkAddressInfo> Addresses => _addresses;

    public IReadOnlyList<FirewallProfileInfo> Firewalls => _firewalls;

    public IReadOnlyList<FirewallProfileInfo> PublicFirewalls => _firewalls.Where(f => f.IsPublic).ToArray();

    public string? LastError => _lastError;

    public string? FirewallError => _firewallError;

    public string? DiscoveryError => _discoveryError;

    public bool PublicFirewall => _publicFirewall;

    public ReceiverSettings Settings
    {
        get
        {
            lock (_settingsGate)
            {
                return _settings.Clone();
            }
        }
    }

    public NetworkAddressInfo? PrimaryAddress
        => _addresses.FirstOrDefault(a => a.IsUp && !a.IsVirtual)
           ?? _addresses.FirstOrDefault(a => a.IsUp);

    public string? PrimaryMac => PrimaryAddress?.Mac;

    public string PrimaryEndpoint => PrimaryAddress is null ? "sin red" : $"{PrimaryAddress.Address}:{TcpPort}";

    public ServerStatus ServerStatus
    {
        get
        {
            var server = _server;
            if (server is not null)
            {
                return server.Status;
            }

            return new ServerStatus(
                false,
                TcpPort,
                Settings.DeviceName,
                Identity?.Fingerprint ?? string.Empty,
                null,
                null,
                null,
                new LatencySnapshot(null, 0, 0, 0, 0, 0),
                _lastError,
                null);
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
        {
            return;
        }

        _settings = await _settingsStore.LoadAsync(cancellationToken).ConfigureAwait(false);
        IsFirstRun = _settingsStore.IsFirstRun;
        Identity = await _identityStore.LoadOrCreateAsync(cancellationToken).ConfigureAwait(false);
        var devices = await _deviceStore.ListAsync(cancellationToken).ConfigureAwait(false);
        _hasPairedDevices = devices.Count > 0;
        _sink.ApplySettings(_settings.Sensitivity, _settings.NaturalScroll, _settings.KeyboardMode);
        await RefreshNetworkAsync(cancellationToken).ConfigureAwait(false);
        if (IsFirstRun)
        {
            // Deja constancia del primer arranque para no repetir el aviso en cada inicio.
            await _settingsStore.SaveAsync(_settings, cancellationToken).ConfigureAwait(false);
        }

        _initialized = true;
        RaiseChanged();
    }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_server is not null)
            {
                return;
            }

            if (!_initialized)
            {
                await InitializeAsync(cancellationToken).ConfigureAwait(false);
            }

            if (Identity is null || !Identity.IsValid())
            {
                throw new InvalidOperationException("No hay identidad de receptor.");
            }

            var settings = Settings;
            var server = new RemoteControlServer(
                new RemoteControlServerOptions
                {
                    HostName = settings.DeviceName,
                    Identity = Identity,
                    Port = TcpPort,
                    Mac = PrimaryMac,
                    PublicFirewallProvider = () => _publicFirewall
                },
                _deviceStore,
                _sink,
                Pairing);

            server.PairingRequested += challenge =>
            {
                PairingRequested?.Invoke(challenge);
                ShowSettingsRequested?.Invoke();
                RaiseChanged();
            };
            server.PairingClosed += () =>
            {
                _ = UpdatePairedFlagAsync();
                PairingClosed?.Invoke();
                RaiseChanged();
            };
            server.StatusChanged += _ => RaiseChanged();
            server.LastErrorChanged += message =>
            {
                _lastError = message;
                Log($"Servidor: {message}");
                RaiseChanged();
            };

            await server.StartAsync(cancellationToken).ConfigureAwait(false);
            _server = server;
            _lastError = null;
            await RefreshFirewallAsync(cancellationToken).ConfigureAwait(false);
            await StartDiscoveryAsync().ConfigureAwait(false);
            RaiseChanged();
        }
        catch (Exception ex)
        {
            _lastError = $"No se pudo arrancar el receptor: {ex.Message}";
            if (_server is not null)
            {
                await _server.DisposeAsync().ConfigureAwait(false);
                _server = null;
            }

            RaiseChanged();
            throw;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task RestartAsync(CancellationToken cancellationToken = default)
    {
        await StopAsync(cancellationToken).ConfigureAwait(false);
        await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        await StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopDiscoveryAsync().ConfigureAwait(false);
            if (_server is not null)
            {
                var server = _server;
                _server = null;
                try
                {
                    await server.StopAsync().ConfigureAwait(false);
                }
                finally
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                }
            }

            RaiseChanged();
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task RefreshNetworkAsync(CancellationToken cancellationToken = default)
    {
        _addresses = _inventory.GetAddresses();
        _sink.ApplySettings(Settings.Sensitivity, Settings.NaturalScroll, Settings.KeyboardMode);
        await RefreshFirewallAsync(cancellationToken).ConfigureAwait(false);
        RaiseChanged();
    }

    public PairingDisplay GetPairingDisplay() => Pairing.EnsurePin();

    public string? BuildPairingUri()
    {
        var address = PrimaryAddress;
        if (address is null)
        {
            return null;
        }

        var pin = Pairing.EnsurePin().Pin;
        return $"lanpad://pair?ip={Uri.EscapeDataString(address.Address.ToString())}&port={TcpPort}&pin={pin}";
    }

    public async Task SaveSettingsAsync(ReceiverSettings updated, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(updated.DeviceName))
        {
            throw new InvalidOperationException("El nombre del equipo no puede estar vacío.");
        }

        updated.DeviceName = updated.DeviceName.Trim();
        if (updated.DeviceName.Length > 64)
        {
            throw new InvalidOperationException("El nombre del equipo no puede superar 64 caracteres.");
        }

        updated.Sensitivity = Math.Clamp(updated.Sensitivity, 0.2, 4.0);
        updated.KeyboardMode = updated.KeyboardMode.Equals("compatible", StringComparison.OrdinalIgnoreCase)
            ? "compatible"
            : "unicode";

        lock (_settingsGate)
        {
            _settings = updated.Clone();
        }

        _sink.ApplySettings(updated.Sensitivity, updated.NaturalScroll, updated.KeyboardMode);
        await _settingsStore.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        IsFirstRun = false;
        try
        {
            StartupRegistration.Apply(updated.StartWithWindows);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _lastError = $"No se pudo cambiar el arranque con Windows: {ex.Message}";
        }

        RaiseChanged();
    }

    public Task<IReadOnlyList<PairedDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
        => _deviceStore.ListAsync(cancellationToken);

    public async Task RevokeAsync(string deviceId, CancellationToken cancellationToken = default)
    {
        if (_server is not null)
        {
            await _server.RevokeDeviceAsync(deviceId).ConfigureAwait(false);
        }
        else
        {
            await _deviceStore.RevokeAsync(deviceId, cancellationToken).ConfigureAwait(false);
        }

        _hasPairedDevices = (await _deviceStore.ListAsync(cancellationToken).ConfigureAwait(false)).Count > 0;
        RaiseChanged();
    }

    public async Task RefreshFirewallAsync(CancellationToken cancellationToken = default)
    {
        var (profiles, error) = await _firewall.InspectAsync(cancellationToken).ConfigureAwait(false);
        _firewalls = profiles;
        _firewallError = error;
        _publicFirewall = profiles.Any(p => p.IsPublic);
        RaiseChanged();
    }

    public void ClearLastError()
    {
        _lastError = null;
        _discoveryError = null;
        RaiseChanged();
    }

    public async ValueTask DisposeAsync()
    {
        _networkMonitor.Dispose();
        await StopAsync().ConfigureAwait(false);
        _lifecycleGate.Dispose();
        _changeGate.Dispose();
    }

    private async Task StartDiscoveryAsync()
    {
        await StopDiscoveryAsync().ConfigureAwait(false);
        _discoveryCts = new CancellationTokenSource();
        _discovery = new DiscoveryResponder(
            () =>
            {
                var settings = Settings;
                return new DiscoveryOffer(
                    1,
                    "offer",
                    settings.DeviceName,
                    TcpPort,
                    _hasPairedDevices,
                    Identity?.Fingerprint ?? string.Empty,
                    Mac: PrimaryMac,
                    PublicFirewall: _publicFirewall);
            },
            _inventory);
        _discovery.Error += ex =>
        {
            _discoveryError = ex.Message;
            Log($"Descubrimiento: {ex}");
            RaiseChanged();
        };
        _discoveryTask = RunDiscoveryAsync(_discovery, _discoveryCts.Token);
    }

    private async Task RunDiscoveryAsync(DiscoveryResponder responder, CancellationToken cancellationToken)
    {
        try
        {
            _discoveryError = null;
            RaiseChanged();
            await responder.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _discoveryError = $"El descubrimiento UDP no está disponible: {ex.Message}";
            Log($"Descubrimiento: {ex}");
            RaiseChanged();
        }
    }

    private async Task StopDiscoveryAsync()
    {
        try
        {
            _discoveryCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (_discoveryTask is not null)
        {
            try
            {
                await _discoveryTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _discoveryCts?.Dispose();
        _discoveryCts = null;
        _discoveryTask = null;
        _discovery = null;
    }

    private async Task HandleNetworkChangedAsync()
    {
        try
        {
            await _changeGate.WaitAsync().ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            _addresses = _inventory.GetAddresses();
            await RefreshFirewallAsync().ConfigureAwait(false);
            if (_server is not null)
            {
                await StartDiscoveryAsync().ConfigureAwait(false);
            }

            RaiseChanged();
        }
        catch (Exception ex)
        {
            _lastError = $"Falló el refresco de red: {ex.Message}";
            RaiseChanged();
        }
        finally
        {
            _changeGate.Release();
        }
    }

    private static void Log(string message)
    {
        try
        {
            LanPadPaths.Ensure();
            File.AppendAllText(
                Path.Combine(LanPadPaths.Directory, "receiver.log"),
                $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
        }
    }

    private void RaiseChanged()
    {
        try
        {
            if (MainThread.IsMainThread)
            {
                Changed?.Invoke();
            }
            else
            {
                MainThread.BeginInvokeOnMainThread(() => Changed?.Invoke());
            }
        }
        catch (Exception)
        {
            // La UI no debe tumbar la red.
        }
    }

    private async Task UpdatePairedFlagAsync()
    {
        try
        {
            var devices = await _deviceStore.ListAsync(CancellationToken.None).ConfigureAwait(false);
            _hasPairedDevices = devices.Count > 0;
            RaiseChanged();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _lastError = $"No se pudo leer la lista de dispositivos: {ex.Message}";
        }
    }
}



