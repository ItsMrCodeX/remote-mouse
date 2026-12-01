using System.Net;
using System.Net.Sockets;
using LanPad.Controller.Controls;
using LanPad.Controller.Models;
using LanPad.Controller.Platforms;
using LanPad.Controller.Services;
using LanPad.Protocol.Client;
using LanPad.Protocol.Discovery;
using LanPad.Protocol.Network;
using LanPad.Protocol.Power;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls.Shapes;

namespace LanPad.Controller;

public sealed class ConnectionPage : ContentPage
{
    private readonly AndroidNetworkBinder _network;
    private readonly DiscoveryService _discovery;
    private readonly KnownDeviceStore _devices;
    private readonly ControllerSettingsStore _settings;
    private readonly SessionDiagnostics _diagnostics;
    private readonly NetworkInventory _inventory;
    private readonly IServiceProvider _services;
    private readonly Label _networkStatus = Ui.Text("Comprobando red...", 14, bold: true);
    private readonly Label _networkDetail = Ui.Text(string.Empty, 12, muted: true);
    private readonly Label _warning = Ui.Text(string.Empty, 13);
    private readonly Label _error = Ui.Text(string.Empty, 13);
    private readonly Label _scanState = Ui.Text("Toca Buscar para empezar.", 13, muted: true);
    private readonly VerticalStackLayout _offers = new() { Spacing = 8 };
    private readonly VerticalStackLayout _history = new() { Spacing = 8 };
    private readonly Entry _manualHost = new() { Placeholder = "IP o nombre de host", Keyboard = Keyboard.Text };
    private readonly Entry _manualPort = new() { Text = "47820", Keyboard = Keyboard.Numeric };
    private readonly Button _scanButton;
    private readonly ActivityIndicator _scanSpinner = new() { IsRunning = false, IsVisible = false, Color = Ui.Accent };
    private readonly HashSet<string> _offerKeys = new(StringComparer.Ordinal);
    private CancellationTokenSource? _scanCts;
    private bool _scanning;
    private bool _networkStarted;
    private bool _autoScanned;
    private bool _connecting;

    public ConnectionPage(
        AndroidNetworkBinder network,
        DiscoveryService discovery,
        KnownDeviceStore devices,
        ControllerSettingsStore settings,
        SessionDiagnostics diagnostics,
        NetworkInventory inventory,
        IServiceProvider services)
    {
        _network = network;
        _discovery = discovery;
        _devices = devices;
        _settings = settings;
        _diagnostics = diagnostics;
        _inventory = inventory;
        _services = services;
        Ui.StylePage(this);

        _scanButton = Ui.Outline("Buscar PCs", ScanAsync, this);
        _warning.SetAppThemeColor(Label.TextColorProperty, Ui.Warning, Ui.WarningDark);
        _warning.IsVisible = false;
        Ui.SetDanger(_error);
        _error.IsVisible = false;
        _network.Changed += OnNetworkChanged;

        Content = BuildContent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_networkStarted)
        {
            _networkStarted = true;
            try
            {
                _network.Start();
            }
            catch (Exception ex)
            {
                ShowError($"No se pudo usar la red local: {ex.Message}");
            }
        }

        RefreshNetwork();
        RefreshHistory();
        if (!_autoScanned)
        {
            _autoScanned = true;
            _ = ScanAsync();
        }
    }

    protected override void OnDisappearing()
    {
        _scanCts?.Cancel();
        base.OnDisappearing();
    }

    private View BuildContent()
    {
        var brand = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new BoxView
                {
                    Color = Ui.Signal,
                    WidthRequest = 8,
                    HeightRequest = 8,
                    CornerRadius = 4,
                    VerticalOptions = LayoutOptions.Center
                },
                Ui.Text("LanPad", 18, bold: true)
            }
        };
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 8
        };
        header.Add(brand, 0, 0);
        header.Add(Ui.IconButton(Ui.Icons.More, ShowMoreAsync, this, 40, filled: true), 1, 0);

        var hero = new VerticalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Ui.Text("Tu PC, a un toque.", 28, bold: true)
            }
        };

        _scanButton.HorizontalOptions = LayoutOptions.Fill;
        var scanButton = _scanButton;
        var qrButton = Ui.Outline("Escanear QR", OpenQrAsync, this);
        qrButton.HorizontalOptions = LayoutOptions.Fill;
        var scanRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 8
        };
        scanRow.Add(scanButton, 0, 0);
        scanRow.Add(qrButton, 1, 0);
        var scanStateRow = new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { _scanSpinner, _scanState }
        };

        var manualRow = new VerticalStackLayout
        {
            Spacing = 8,
            Children =
            {
                _manualHost,
                new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition(new GridLength(120)),
                        new ColumnDefinition(GridLength.Auto)
                    },
                    ColumnSpacing = 8,
                    Children =
                    {
                        _manualPort,
                        Ui.Primary("Conectar", ConnectManualAsync, this, compact: true)
                    }
                }
            }
        };
        ((Grid)manualRow.Children[1]).SetColumn((View)((Grid)manualRow.Children[1]).Children[1], 1);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(18, 18, 18, 36),
                Spacing = 14,
                Children =
                {
                    header,
                    hero,
                    Ui.Card(
                        new HorizontalStackLayout
                        {
                            Spacing = 10,
                            Children =
                            {
                                Ui.Icon(Ui.Icons.Wifi, 18, accent: true),
                                new VerticalStackLayout
                                {
                                    Spacing = 2,
                                    Children = { _networkStatus, _networkDetail }
                                }
                            }
                        },
                        _warning,
                        _error),
                    Ui.Card(
                        Ui.Section("Equipos en la red"),
                        scanRow,
                        scanStateRow,
                        _offers),
                    Ui.Card(
                        Ui.Section("Conexión manual"),
                        manualRow),
                    Ui.Card(
                        Ui.Section("Equipos conocidos"),
                        _history)
                }
            }
        };
    }

    private async Task ShowMoreAsync()
    {
        var choice = await DisplayActionSheetAsync("LanPad", "Cancelar", null, "Información", "Ajustes", "Diagnóstico");
        switch (choice)
        {
            case "Información":
                await Navigation.PushAsync(new InfoPage());
                break;
            case "Ajustes":
                await Navigation.PushAsync(ActivatorUtilities.CreateInstance<SettingsPage>(_services));
                break;
            case "Diagnóstico":
                await Navigation.PushAsync(ActivatorUtilities.CreateInstance<DiagnosticsPage>(_services));
                break;
        }
    }

    private async Task ScanAsync()
    {
        if (_scanning || _connecting)
        {
            return;
        }

        if (!_network.HasLocalNetwork)
        {
            SetScanState("Esperando la red...");
            for (var i = 0; i < 30 && !_network.HasLocalNetwork; i++)
            {
                await Task.Delay(100);
            }

            RefreshNetwork();
        }

        if (!_network.HasLocalNetwork)
        {
            SetScanState("No hay red local. Conecta el celular a la misma Wi-Fi o Ethernet.");
            return;
        }

        _scanning = true;
        _scanButton.IsEnabled = false;
        _scanSpinner.IsVisible = true;
        _scanSpinner.IsRunning = true;
        SetScanState("Buscando...");
        _offers.Clear();
        _offerKeys.Clear();
        _diagnostics.OffersFound = 0;
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var found = 0;

        try
        {
            var offers = await _discovery.ScanAsync(offer =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    if (AddOffer(offer))
                    {
                        found++;
                    }
                });
            }, _scanCts.Token);

            _diagnostics.OffersFound = offers.Count;
            _diagnostics.Notify();
            SetScanState(offers.Count == 0
                ? "No apareció ningún PC. Revisa el firewall o la red."
                : offers.Count == 1 ? "1 equipo encontrado" : $"{offers.Count} equipos encontrados");
        }
        catch (OperationCanceledException)
        {
            SetScanState("Búsqueda cancelada.");
        }
        catch (Exception ex)
        {
            SetScanState("No se pudo buscar.");
            ShowError(ex.Message);
        }
        finally
        {
            _scanning = false;
            SetEnabled(true);
            _scanSpinner.IsRunning = false;
            _scanSpinner.IsVisible = false;
            _ = found;
        }
    }

    private bool AddOffer(DiscoveryOffer offer)
    {
        var ip = offer.Ip;
        if (string.IsNullOrWhiteSpace(ip))
        {
            return false;
        }

        if (!IPAddress.TryParse(ip, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var lastOctet = parsed.GetAddressBytes()[3];
        if (IPAddress.IsLoopback(parsed) || lastOctet is 0 or 255)
        {
            return false;
        }

        var key = $"{offer.Fp}:{ip}:{offer.Port}";
        if (!_offerKeys.Add(key))
        {
            return false;
        }

        var known = _devices.FindByFingerprint(offer.Fp) ?? _devices.FindForEndpoint(ip, offer.Port, offer.Fp);
        var detail = $"{ip}:{offer.Port} · " + (known?.SecretProtected is not null ? "Emparejado" : "Pide PIN");
        if (offer.PublicFirewall)
        {
            _diagnostics.PublicFirewall = true;
        }

        var row = new Border
        {
            Padding = 12,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            StrokeThickness = 1
        };
        row.SetAppThemeColor(VisualElement.BackgroundColorProperty, Ui.CardLight, Ui.CardRaisedDark);
        row.SetAppThemeColor(Border.StrokeProperty, Ui.BorderLight, Ui.BorderDark);

        var layout = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 10
        };
        var info = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 10
        };
        info.Add(Ui.Icon(Ui.Icons.Desktop, 20, accent: true), 0, 0);
        var infoStack = new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                Ui.Text(offer.Name, 15, bold: true),
                Ui.Text(detail, 12, muted: true)
            }
        };
        if (offer.PublicFirewall)
        {
            var warning = Ui.Text("Firewall en Público", 11);
            warning.SetAppThemeColor(Label.TextColorProperty, Ui.Warning, Ui.WarningDark);
            infoStack.Add(warning);
        }

        info.Add(infoStack, 1, 0);
        layout.Add(info, 0, 0);
        layout.Add(Ui.Primary("Conectar", () => ConnectOfferAsync(offer), this, compact: true), 1, 0);
        row.Content = layout;
        _offers.Add(row);
        return true;
    }

    private async Task ConnectOfferAsync(DiscoveryOffer offer)
    {
        if (!IPAddress.TryParse(offer.Ip, out var address))
        {
            ShowError("No se pudo leer la dirección de ese equipo.");
            return;
        }

        var known = _devices.FindByFingerprint(offer.Fp) ?? _devices.FindForEndpoint(offer.Ip!, offer.Port, offer.Fp);
        var target = new ConnectionTarget(
            offer.Name,
            offer.Ip!,
            address,
            offer.Port,
            offer.Fp,
            offer.Mac,
            known);
        await ConnectToAsync(target);
    }

    private async Task ConnectManualAsync()
    {
        var host = _manualHost.Text?.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            ShowError("Escribe una IP o un nombre de host.");
            return;
        }

        if (!int.TryParse(_manualPort.Text, out var port) || port is < 1 or > 65535)
        {
            ShowError("El puerto debe estar entre 1 y 65535.");
            return;
        }

        try
        {
            IPAddress? address = null;
            if (IPAddress.TryParse(host, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
            {
                address = parsed;
            }
            else
            {
                var resolved = await Dns.GetHostAddressesAsync(host).WaitAsync(TimeSpan.FromSeconds(8));
                address = resolved.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            }

            if (address is null)
            {
                ShowError("No se encontró una dirección para ese nombre.");
                return;
            }

            var known = _devices.FindForEndpoint(address.ToString(), port);
            var target = new ConnectionTarget(
                known?.Name ?? host,
                host,
                address,
                port,
                known?.Fingerprint,
                known?.Mac,
                known);
            await ConnectToAsync(target);
        }
        catch (TimeoutException)
        {
            ShowError("La búsqueda del nombre tardó demasiado.");
            _diagnostics.ManualTimeout = true;
            _diagnostics.Notify();
        }
        catch (SocketException ex)
        {
            ShowError($"No se encontró ese nombre: {ex.Message}");
        }
    }

    private async Task ConnectToAsync(ConnectionTarget target, string? qrPin = null)
    {
        if (_connecting)
        {
            return;
        }

        if (!_network.HasLocalNetwork)
        {
            ShowError("No hay Wi-Fi ni Ethernet. LanPad no usa datos móviles.");
            return;
        }

        _connecting = true;
        HideError();
        SetEnabled(false);
        SetScanState($"Conectando a {target.Name}...");
        RemoteClient? client = null;
        string? capturedSecret = null;
        string? capturedMac = null;
        string? capturedFingerprint = null;
        var qrPinUsed = false;

        try
        {
            client = new RemoteClient(new RemoteClientOptions
            {
                DeviceId = _settings.DeviceId,
                DeviceName = _settings.Current.DeviceName,
                PinProvider = async prompt =>
                {
                    if (!qrPinUsed && !string.IsNullOrWhiteSpace(qrPin))
                    {
                        qrPinUsed = true;
                        return qrPin;
                    }

                    return await MainThread.InvokeOnMainThreadAsync(() => DisplayPromptAsync(
                        "PIN de la PC",
                        $"{prompt.AttemptsLeft} intento(s). La PC muestra el PIN en sus ajustes.",
                        "Emparejar",
                        "Cancelar",
                        "6 dígitos",
                        6,
                        Keyboard.Numeric));
                },
                SecretAcquired = (secret, mac, fp) =>
                {
                    capturedSecret = secret;
                    capturedMac = mac;
                    capturedFingerprint = fp;
                    return Task.CompletedTask;
                }
            });

            var known = target.Known ?? _devices.FindByFingerprint(target.Fingerprint);
            var secret = known is null ? null : _devices.GetSecret(known);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            var info = await client.ConnectAsync(target.Address, target.Port, target.Name, secret, timeout.Token);

            KnownDevice? saved = null;
            if (capturedSecret is not null)
            {
                saved = _devices.SavePaired(
                    info.HostName,
                    capturedFingerprint ?? target.Fingerprint,
                    capturedMac ?? target.Mac,
                    target.Address.ToString(),
                    target.Port,
                    capturedSecret);
            }
            else if (known is not null)
            {
                _devices.RecordSeen(known, info.HostName, target.Address.ToString(), target.Port, info.Mac);
                saved = known;
            }

            _diagnostics.HostName = info.HostName;
            _diagnostics.HostIp = target.Address.ToString();
            _diagnostics.Port = target.Port;
            _diagnostics.Connected = true;
            _diagnostics.ConnectedSince = DateTimeOffset.UtcNow;
            _diagnostics.PublicFirewall = info.PublicFirewall || _diagnostics.PublicFirewall;
            _diagnostics.LastError = null;
            _diagnostics.OffersFound = _offerKeys.Count;
            _diagnostics.Notify();
            var finalTarget = target with
            {
                Name = info.HostName,
                Fingerprint = capturedFingerprint ?? target.Fingerprint,
                Mac = capturedMac ?? target.Mac,
                Known = saved
            };

            RemotePage remote = null!;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                RefreshHistory();
                remote = ActivatorUtilities.CreateInstance<RemotePage>(_services, finalTarget, client);
            });
            client = null;
            await MainThread.InvokeOnMainThreadAsync(async () => await Navigation.PushAsync(remote));
        }
        catch (RemoteClientException ex)
        {
            ShowError(Humanize(ex));
            _diagnostics.LastError = Humanize(ex);
            if (ex.Code == "timeout" && _diagnostics.OffersFound == 0)
            {
                _diagnostics.ManualTimeout = true;
                ShowError($"{Humanize(ex)} Si el escaneo no encontró nada, el router puede aislar dispositivos.");
            }

            _diagnostics.Notify();
        }
        catch (OperationCanceledException)
        {
            ShowError("La conexión tardó demasiado. Revisa la IP, el firewall y que la PC esté encendida.");
        }
        catch (Exception ex)
        {
            ShowError($"No se pudo conectar: {ex.Message}");
        }
        finally
        {
            if (client is not null)
            {
                await client.DisposeAsync();
            }

            _connecting = false;
            SetEnabled(true);
            SetScanState("Listo.");
        }
    }

    private void RefreshNetwork()
    {
        _networkStatus.Text = _network.HasLocalNetwork
            ? _network.TransportLabel
            : "Sin red";
        _networkStatus.SetAppThemeColor(Label.TextColorProperty,
            _network.HasLocalNetwork ? Ui.Accent : Ui.Warning,
            _network.HasLocalNetwork ? Ui.AccentDark : Ui.WarningDark);

        var addresses = _inventory.GetAddresses().Where(a => a.IsUp).ToArray();
        var boundInterface = _network.InterfaceName;
        var bound = string.IsNullOrWhiteSpace(boundInterface)
            ? Array.Empty<NetworkAddressInfo>()
            : addresses
                .Where(a => string.Equals(a.InterfaceName, boundInterface, StringComparison.OrdinalIgnoreCase))
                .ToArray();
        var primary = bound.FirstOrDefault(a => !a.IsVirtual) ?? bound.FirstOrDefault()
                      ?? addresses.FirstOrDefault(a => !a.IsVirtual) ?? addresses.FirstOrDefault();
        _networkDetail.Text = primary is null
            ? "Sin IPv4 local"
            : $"{primary.Address} · red local";

        _warning.IsVisible = _network.WifiWithoutInternet;
        _warning.Text = _network.WifiWithoutInternet
            ? "Esta Wi-Fi no tiene internet. LanPad usa la red local."
            : string.Empty;

        _diagnostics.Transport = _network.TransportLabel;
        _diagnostics.InterfaceName = _network.InterfaceName;
        _diagnostics.WifiWithoutInternet = _network.WifiWithoutInternet;
        _diagnostics.Addresses = (bound.Length > 0 ? bound : addresses)
            .Select(a => $"{a.Label}: {a.Address}")
            .ToArray();
        _diagnostics.Notify();
    }

    private void RefreshHistory()
    {
        _history.Clear();
        var devices = _devices.List();
        if (devices.Count == 0)
        {
            _history.Add(Ui.Text("Todavía no hay equipos emparejados.", 13, muted: true));
            return;
        }

        foreach (var device in devices)
        {
            var paired = !string.IsNullOrWhiteSpace(device.SecretProtected);
            var date = device.LastSeen.LocalDateTime.Date == DateTime.Today
                ? "hoy"
                : device.LastSeen.LocalDateTime.ToString("dd/MM");
            var detail = $"{(paired ? "Emparejado" : "Pide PIN")} · {date}";
            var buttons = new HorizontalStackLayout { Spacing = 6 };
            if (_settings.Current.WolEnabled && !string.IsNullOrWhiteSpace(device.Mac))
            {
                buttons.Add(Ui.Outline("Encender PC", () => WakeAsync(device), this));
            }

            buttons.Add(Ui.Primary("Conectar", () => ConnectKnownAsync(device), this, compact: true));

            var row = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)
                },
                ColumnSpacing = 8
            };
            row.Add(new VerticalStackLayout
            {
                Spacing = 2,
                Children = { Ui.Text(device.Name, 15, bold: true), Ui.Text(detail, 12, muted: true) }
            }, 0, 0);
            row.Add(buttons, 1, 0);
            _history.Add(row);
        }
    }

    private async Task ConnectKnownAsync(KnownDevice device)
    {
        if (!IPAddress.TryParse(device.Ip, out var address))
        {
            ShowError("La dirección guardada ya no sirve. Conecta a mano.");
            return;
        }

        await ConnectToAsync(new ConnectionTarget(
            device.Name,
            device.Host(),
            address,
            device.Port,
            device.Fingerprint,
            device.Mac,
            device));
    }

    private async Task WakeAsync(KnownDevice device)
    {
        if (string.IsNullOrWhiteSpace(device.Mac))
        {
            await DisplayAlertAsync("Sin MAC", "Este equipo no tiene una MAC guardada.", "Cerrar");
            return;
        }

        var confirmed = await DisplayAlertAsync(
            "Encender PC",
            "Se enviará un magic packet. Requiere Wake-on-LAN activado en BIOS y en el driver de la tarjeta. ¿Continuar?",
            "Enviar",
            "Cancelar");
        if (!confirmed)
        {
            return;
        }

        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.EnableBroadcast = true;
            var unicast = IPAddress.TryParse(device.Ip, out var ip) ? ip : null;
            await WakeOnLan.SendAsync(udp, device.Mac, unicast);
            await DisplayAlertAsync(
                "Magic packet enviado",
                "Si la PC no enciende, revisa BIOS, driver y que la MAC sea la del adaptador conectado.",
                "Cerrar");
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("No se pudo enviar", ex.Message, "Cerrar");
        }
    }

    private async Task OpenQrAsync()
    {
        var page = new QrScanPage(async payload =>
        {
            if (!IPAddress.TryParse(payload.Ip, out var address))
            {
                ShowError("El QR no trae una dirección válida.");
                return;
            }

            var known = _devices.FindByFingerprint(payload.Fingerprint) ??
                        _devices.FindForEndpoint(address.ToString(), payload.Port);
            await ConnectToAsync(
                new ConnectionTarget("PC por QR", address.ToString(), address, payload.Port, payload.Fingerprint, null, known)
                {
                    Mac = known?.Mac
                },
                payload.Pin);
        });

        await Navigation.PushAsync(page);
    }

    private void OnNetworkChanged() => MainThread.BeginInvokeOnMainThread(RefreshNetwork);

    private void ShowError(string message)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => ShowError(message));
            return;
        }

        _error.Text = message;
        _error.IsVisible = true;
    }

    private void HideError()
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(HideError);
            return;
        }

        _error.IsVisible = false;
    }

    private void SetEnabled(bool enabled)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => SetEnabled(enabled));
            return;
        }

        _scanButton.IsEnabled = enabled;
        _manualHost.IsEnabled = enabled;
        _manualPort.IsEnabled = enabled;
    }

    private void SetScanState(string message)
    {
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(() => SetScanState(message));
            return;
        }

        _scanState.Text = message;
    }

    private static string Humanize(RemoteClientException ex) => ex.Code switch
    {
        "no_network" => "Sin red local. Conecta el celular a la misma red que la PC.",
        "timeout" => "La PC no respondió a tiempo. Puede estar apagada, dormida o el firewall bloquea.",
        "pin_incorrect" => ex.Message,
        "locked" => ex.Message,
        "busy" => "La PC ya tiene otra sesión. Se reintentará al reconectar.",
        "needs_pairing" => "La PC ya no confía en este celular. Revócalo en la PC y vuelve a emparejar.",
        "version_mismatch" => "Las versiones de LanPad no coinciden.",
        "rejected" => ex.Message,
        _ => ex.Message
    };
}

public sealed record QrPairPayload(string Ip, int Port, string Pin, string? Fingerprint);

internal static class KnownDeviceExtension
{
    public static string Host(this KnownDevice device)
        => string.IsNullOrWhiteSpace(device.Fingerprint) ? device.Ip : device.Name;
}



