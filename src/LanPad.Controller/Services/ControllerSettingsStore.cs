using System.Text.Json;
using Microsoft.Maui.Storage;

namespace LanPad.Controller.Services;

public sealed class ControllerSettings
{
    public double Sensitivity { get; set; } = 1.0;

    public double Acceleration { get; set; } = 1.0;

    public double Haptics { get; set; } = 1.0;

    public bool WolEnabled { get; set; }

    public string DeviceName { get; set; } = string.Empty;

    public bool TapToPosition { get; set; }

    public bool InvertScroll { get; set; } = true;

    public ControllerSettings Clone() => new()
    {
        Sensitivity = Sensitivity,
        Acceleration = Acceleration,
        Haptics = Haptics,
        WolEnabled = WolEnabled,
        DeviceName = DeviceName,
        TapToPosition = TapToPosition,
        InvertScroll = InvertScroll
    };
}

public sealed class ControllerSettingsStore
{
    private const string SettingsKey = "lanpad.controller.settings";
    private const string DeviceIdKey = "lanpad.controller.deviceId";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private ControllerSettings _current;

    public ControllerSettingsStore()
    {
        _current = Load();
        if (string.IsNullOrWhiteSpace(_current.DeviceName))
        {
            _current.DeviceName = DeviceInfo.Current.Name ?? "Celular";
        }

        DeviceId = Preferences.Default.Get(DeviceIdKey, string.Empty);
        if (string.IsNullOrWhiteSpace(DeviceId))
        {
            DeviceId = Guid.NewGuid().ToString();
            Preferences.Default.Set(DeviceIdKey, DeviceId);
        }
    }

    public string DeviceId { get; }

    public ControllerSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current.Clone();
            }
        }
    }

    public void Save(ControllerSettings settings)
    {
        lock (_gate)
        {
            _current = settings.Clone();
            Preferences.Default.Set(SettingsKey, JsonSerializer.Serialize(_current, Options));
        }
    }

    public void Update(Action<ControllerSettings> change)
    {
        lock (_gate)
        {
            var copy = _current.Clone();
            change(copy);
            _current = copy;
            Preferences.Default.Set(SettingsKey, JsonSerializer.Serialize(_current, Options));
        }
    }

    private static ControllerSettings Load()
    {
        var json = Preferences.Default.Get(SettingsKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ControllerSettings();
        }

        try
        {
            return JsonSerializer.Deserialize<ControllerSettings>(json, Options) ?? new ControllerSettings();
        }
        catch (JsonException)
        {
            return new ControllerSettings();
        }
    }
}

