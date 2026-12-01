using LanPad.Controller.Controls;
using LanPad.Controller.Platforms;
using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace LanPad.Controller;

public sealed class QrScanPage : ContentPage
{
    private readonly Func<QrPairPayload, Task> _onCode;
    private readonly CameraBarcodeReaderView _camera = new()
    {
        IsDetecting = false,
        Options = new BarcodeReaderOptions
        {
            Formats = BarcodeFormats.TwoDimensional,
            AutoRotate = true,
            Multiple = false,
            TryHarder = true
        }
    };
    private readonly Label _status = Ui.Text("Pidiendo permiso de cámara...", 13, muted: true);
    private bool _handled;

    public QrScanPage(Func<QrPairPayload, Task> onCode)
    {
        _onCode = onCode;
        Ui.StylePage(this);
        Title = "Escanear QR";
        Content = BuildContent();
        _camera.BarcodesDetected += OnDetected;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        ScreenKeeper.Set(true);
        if (!BarcodeScanning.IsSupported)
        {
            _status.Text = "Este celular no tiene cámara compatible con el escáner.";
            return;
        }

        try
        {
            var permission = await Permissions.RequestAsync<Permissions.Camera>();
            if (permission != PermissionStatus.Granted)
            {
                _status.Text = "Sin permiso de cámara no se puede leer el QR. Puedes conectar a mano.";
                return;
            }

            _camera.IsDetecting = true;
            _status.Text = "Apunta al QR de ajustes de la PC.";
        }
        catch (Exception ex)
        {
            _status.Text = $"No se pudo abrir la cámara: {ex.Message}";
        }
    }

    protected override void OnDisappearing()
    {
        _camera.IsDetecting = false;
        ScreenKeeper.Set(false);
        base.OnDisappearing();
    }

    private View BuildContent()
    {
        var header = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)
            },
            ColumnSpacing = 6
        };
        header.Add(Ui.BackButton(this), 0, 0);
        header.Add(new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Text("Escanear QR", 22, bold: true)
            }
        }, 1, 0);

        var frame = new Border
        {
            HeightRequest = 360,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 18 },
            StrokeThickness = 1,
            Content = _camera
        };

        return new VerticalStackLayout
        {
            Padding = new Thickness(18, 18, 18, 30),
            Spacing = 14,
            Children =
            {
                header,
                frame,
                _status
            }
        };
    }

    private void OnDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        if (_handled)
        {
            return;
        }

        var value = e.Results?.FirstOrDefault()?.Value;
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!TryParse(value, out var payload) || payload is null)
        {
            MainThread.BeginInvokeOnMainThread(() => _status.Text = "Ese QR no es de LanPad.");
            return;
        }

        _handled = true;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                _camera.IsDetecting = false;
                await Navigation.PopAsync();
                await _onCode(payload);
            }
            catch (Exception ex)
            {
                _status.Text = $"No se pudo abrir la conexión: {ex.Message}";
            }
        });
    }

    private static bool TryParse(string value, out QrPairPayload? payload)
    {
        payload = null;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || !uri.Scheme.Equals("lanpad", StringComparison.OrdinalIgnoreCase)
            || !uri.Host.Equals("pair", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2)
            {
                query[parts[0]] = Uri.UnescapeDataString(parts[1]);
            }
        }

        if (!query.TryGetValue("ip", out var ip)
            || !query.TryGetValue("pin", out var pin)
            || pin.Length != 6
            || !pin.All(char.IsAsciiDigit))
        {
            return false;
        }

        var port = query.TryGetValue("port", out var rawPort) && int.TryParse(rawPort, out var parsedPort)
            ? parsedPort
            : 47820;
        query.TryGetValue("fp", out var fingerprint);
        payload = new QrPairPayload(ip, port, pin, fingerprint);
        return true;
    }
}
