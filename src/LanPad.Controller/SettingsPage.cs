using LanPad.Controller.Controls;
using LanPad.Controller.Services;

namespace LanPad.Controller;

public sealed class SettingsPage : ContentPage
{
    private readonly ControllerSettingsStore _settings;
    private readonly Slider _sensitivity;
    private readonly Label _sensitivityValue;
    private readonly Slider _acceleration;
    private readonly Label _accelerationValue;
    private readonly Slider _haptics;
    private readonly Label _hapticsValue;
    private readonly Switch _wol;
    private readonly Switch _tapToPosition;
    private readonly Switch _invertScroll;
    private readonly Entry _deviceName;
    private readonly Label _status = Ui.Text(string.Empty, 13, muted: true);

    public SettingsPage(ControllerSettingsStore settings)
    {
        _settings = settings;
        Ui.StylePage(this);
        var current = settings.Current;

        _sensitivity = new Slider(0.5, 3, current.Sensitivity);
        _sensitivityValue = Ui.Text($"{current.Sensitivity:0.00}×", 13, muted: true);
        _acceleration = new Slider(0, 2, current.Acceleration);
        _accelerationValue = Ui.Text($"{current.Acceleration:0.00}×", 13, muted: true);
        _haptics = new Slider(0, 2, current.Haptics);
        _hapticsValue = Ui.Text(current.Haptics <= 0 ? "Apagada" : $"{current.Haptics:0.0}", 13, muted: true);
        _wol = new Switch { IsToggled = current.WolEnabled };
        _tapToPosition = new Switch { IsToggled = current.TapToPosition };
        _invertScroll = new Switch { IsToggled = current.InvertScroll };
        _deviceName = new Entry { Text = current.DeviceName };
        Ui.StyleSlider(_sensitivity);
        Ui.StyleSlider(_acceleration);
        Ui.StyleSlider(_haptics);
        Ui.StyleSwitch(_wol);
        Ui.StyleSwitch(_tapToPosition);
        Ui.StyleSwitch(_invertScroll);

        _sensitivity.ValueChanged += (_, e) => _sensitivityValue.Text = $"{e.NewValue:0.00}×";
        _acceleration.ValueChanged += (_, e) => _accelerationValue.Text = $"{e.NewValue:0.00}×";
        _haptics.ValueChanged += (_, e) => _hapticsValue.Text = e.NewValue <= 0 ? "Apagada" : $"{e.NewValue:0.0}";

        Content = BuildContent();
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
        header.Add(Ui.Text("Ajustes", 24, bold: true), 1, 0);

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
                        Ui.Section("Touchpad"),
                        Ui.Labeled("Sensibilidad", new VerticalStackLayout { Children = { _sensitivity, _sensitivityValue } }),
                        Ui.Labeled("Aceleración", new VerticalStackLayout { Children = { _acceleration, _accelerationValue } }),
                        Ui.Row(Ui.Text("Toque para posicionar", 14), _tapToPosition)),
                    Ui.Card(
                        Ui.Section("Scroll"),
                        Ui.Row(Ui.Text("Invertir scroll", 14), _invertScroll)),
                    Ui.Card(
                        Ui.Section("Vibración"),
                        Ui.Labeled("Intensidad", new VerticalStackLayout { Children = { _haptics, _hapticsValue } })),
                    Ui.Card(
                        Ui.Section("Equipo"),
                        Ui.Labeled("Nombre visible", _deviceName)),
                    Ui.Card(
                        Ui.Section("Wake-on-LAN"),
                        Ui.Row(Ui.Text("Encender PC", 14), _wol)),
                    Ui.Primary("Guardar", SaveAsync, this),
                    _status
                }
            }
        };
    }

    private async Task SaveAsync()
    {
        var updated = new ControllerSettings
        {
            Sensitivity = _sensitivity.Value,
            Acceleration = _acceleration.Value,
            Haptics = _haptics.Value,
            WolEnabled = _wol.IsToggled,
            DeviceName = string.IsNullOrWhiteSpace(_deviceName.Text) ? "Celular" : _deviceName.Text.Trim(),
            TapToPosition = _tapToPosition.IsToggled,
            InvertScroll = _invertScroll.IsToggled
        };
        _settings.Save(updated);
        _status.Text = "Ajustes guardados.";
        await Task.CompletedTask;
    }
}

