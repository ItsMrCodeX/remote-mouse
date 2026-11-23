using System.Text.Json;

namespace LanPad.Receiver.Services;

public sealed class ReceiverSettings
{
    public string DeviceName { get; set; } = Environment.MachineName;

    public double Sensitivity { get; set; } = 1.0;

    public bool NaturalScroll { get; set; } = true;

    public bool StartWithWindows { get; set; }

    public string KeyboardMode { get; set; } = "unicode";

    public ReceiverSettings Clone() => new()
    {
        DeviceName = DeviceName,
        Sensitivity = Sensitivity,
        NaturalScroll = NaturalScroll,
        StartWithWindows = StartWithWindows,
        KeyboardMode = KeyboardMode
    };
}

public static class LanPadPaths
{
    public static string Directory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LanPad");

    public static string SettingsFile => Path.Combine(Directory, "settings.json");
    public static string IdentityFile => Path.Combine(Directory, "host.json");
    public static string DevicesFile => Path.Combine(Directory, "devices.json");

    public static void Ensure()
        => System.IO.Directory.CreateDirectory(Directory);
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public bool IsFirstRun { get; private set; }

    public async Task<ReceiverSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        LanPadPaths.Ensure();
        if (!File.Exists(LanPadPaths.SettingsFile))
        {
            IsFirstRun = true;
            return new ReceiverSettings();
        }

        try
        {
            await using var stream = File.OpenRead(LanPadPaths.SettingsFile);
            var settings = await JsonSerializer.DeserializeAsync<ReceiverSettings>(stream, Options, cancellationToken)
                .ConfigureAwait(false);
            return settings ?? new ReceiverSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            IsFirstRun = true;
            return new ReceiverSettings();
        }
    }

    public async Task SaveAsync(ReceiverSettings settings, CancellationToken cancellationToken = default)
    {
        LanPadPaths.Ensure();
        var temp = LanPadPaths.SettingsFile + ".tmp";
        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, settings, Options, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, LanPadPaths.SettingsFile, overwrite: true);
        IsFirstRun = false;
    }
}
