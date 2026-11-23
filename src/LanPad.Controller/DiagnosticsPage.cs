using LanPad.Controller.Controls;
using LanPad.Controller.Platforms;
using LanPad.Controller.Services;

namespace LanPad.Controller;

public sealed class DiagnosticsPage : ContentPage
{
    private readonly SessionDiagnostics _diagnostics;
    private readonly AndroidNetworkBinder _network;
    private readonly Label _networkLabel = Ui.Text("—", 14, bold: true);
    private readonly Label _interfaceLabel = Ui.Text("—", 12, muted: true);
    private readonly Label _addressesLabel = Ui.Text("—", 12, muted: true);
    private readonly Label _sessionLabel = Ui.Text("—", 14, bold: true);
    private readonly Label _latencyLabel = Ui.Text("—", 22, bold: true);
    private readonly Label _p95Label = Ui.Text("—", 14);
    private readonly Label _lossLabel = Ui.Text("—", 14);
    private readonly Label _offersLabel = Ui.Text("—", 13);
    private readonly Label _errorLabel = Ui.Text("ninguno", 13);
    private readonly Label _warningLabel = Ui.Text(string.Empty, 13);
    private readonly Label _publicFirewall = Ui.Text(string.Empty, 13);
    private readonly IDispatcherTimer _timer;

    public DiagnosticsPage(
        SessionDiagnostics diagnostics,
        AndroidNetworkBinder network)
    {
        _diagnostics = diagnostics;
        _network = network;
        Ui.StylePage(this);
        _warningLabel.SetAppThemeColor(Label.TextColorProperty, Ui.Warning, Ui.WarningDark);
        _publicFirewall.SetAppThemeColor(Label.TextColorProperty, Ui.Warning, Ui.WarningDark);

        Content = BuildContent();
        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => Refresh();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        Refresh();
        _timer.Start();
    }

    protected override void OnDisappearing()
    {
        _timer.Stop();
        base.OnDisappearing();
    }

    private View BuildContent()
    {
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 6
        };
        header.Add(Ui.BackButton(this), 0, 0);
        header.Add(Ui.Text("Diagnóstico", 24, bold: true), 1, 0);
        header.Add(Ui.Outline("Actualizar", async () => { Refresh(); await Task.CompletedTask; }, this), 2, 0);

        return new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(18, 18, 18, 36),
                Spacing = 14,
                Children =
                {
                    header,
                    Ui.Card(
                        Ui.Section("Red del celular"),
                        _networkLabel,
                        _interfaceLabel,
                        _addressesLabel,
                        _warningLabel,
                        _publicFirewall),
                    Ui.Card(
                        Ui.Section("Sesión"),
                        _sessionLabel,
                        new Grid
                        {
                            ColumnDefinitions =
                            {
                                new ColumnDefinition(GridLength.Star),
                                new ColumnDefinition(GridLength.Star),
                                new ColumnDefinition(GridLength.Star)
                            },
                            Children =
                            {
                                Metric("Latencia", _latencyLabel, 0),
                                Metric("p95", _p95Label, 1),
                                Metric("Pérdida", _lossLabel, 2)
                            }
                        }),
                    Ui.Card(
                        Ui.Section("Búsqueda"),
                        _offersLabel),
                    Ui.Card(
                        Ui.Section("Último error"),
                        _errorLabel)
                }
            }
        };
    }

    private static View Metric(string title, Label value, int column)
    {
        var stack = new VerticalStackLayout
        {
            Spacing = 2,
            Children = { Ui.Text(title, 12, muted: true), value }
        };
        stack.SetValue(Grid.ColumnProperty, column);
        value.SetAppThemeColor(Label.TextColorProperty, Ui.Accent, Ui.AccentDark);
        return stack;
    }

    private void Refresh()
    {
        _networkLabel.Text = $"Red elegida: {_diagnostics.Transport}" +
                             (_diagnostics.WifiWithoutInternet ? " · sin internet" : string.Empty);
        _interfaceLabel.Text = $"Interfaz: {_diagnostics.InterfaceName ?? _network.InterfaceName ?? "desconocida"} · puerto 47820";
        _addressesLabel.Text = _diagnostics.Addresses.Count == 0
            ? "IPs locales: ninguna"
            : "IPs locales:\n" + string.Join('\n', _diagnostics.Addresses);
        _sessionLabel.Text = _diagnostics.Connected
            ? $"{_diagnostics.HostName} · {_diagnostics.HostIp}:{_diagnostics.Port}" +
              (_diagnostics.ConnectedSince is { } since ? $" · desde {since.LocalDateTime:HH:mm:ss}" : string.Empty)
            : "Sin sesión";
        _latencyLabel.Text = _diagnostics.Latency.CurrentMs is { } current ? $"{current:0.0} ms" : "—";
        _p95Label.Text = $"{_diagnostics.Latency.P95Ms:0.0} ms";
        _lossLabel.Text = _diagnostics.Latency.LossPercent;
        _offersLabel.Text = $"Equipos vistos: {_diagnostics.OffersFound} · reintentos: {_diagnostics.ReconnectAttempts}";
        _errorLabel.Text = _diagnostics.LastError ?? "Ninguno.";
        _errorLabel.SetAppThemeColor(Label.TextColorProperty,
            _diagnostics.LastError is null ? Ui.MutedLight : Ui.Danger,
            _diagnostics.LastError is null ? Ui.MutedDark : Ui.WarningDark);
        _warningLabel.IsVisible = _diagnostics.WifiWithoutInternet;
        _warningLabel.Text = _diagnostics.WifiWithoutInternet
            ? "Esta Wi-Fi no tiene internet. LanPad usa la red local."
            : string.Empty;
        _publicFirewall.IsVisible = _diagnostics.PublicFirewall;
        _publicFirewall.Text = _diagnostics.PublicFirewall
            ? "Firewall en Público. El celular no podrá entrar."
            : string.Empty;
    }
}

