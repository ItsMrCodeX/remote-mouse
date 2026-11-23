using System.Text.Json;
using LanPad.Controller.Platforms;
using Microsoft.Maui.Storage;

namespace LanPad.Controller.Services;

public sealed class KnownDevice
{
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Fingerprint { get; set; }
    public string Ip { get; set; } = string.Empty;
    public int Port { get; set; } = 47820;
    public string? Mac { get; set; }
    public string? SecretProtected { get; set; }
    public DateTimeOffset LastSeen { get; set; }

    public KnownDevice Clone() => new()
    {
        Key = Key,
        Name = Name,
        Fingerprint = Fingerprint,
        Ip = Ip,
        Port = Port,
        Mac = Mac,
        SecretProtected = SecretProtected,
        LastSeen = LastSeen
    };
}

/// <summary>
/// Historial y secretos. El secreto nunca se guarda en claro: el vault lo envuelve
/// con una clave del Android Keystore antes de escribir el JSON en Preferences.
/// </summary>
public sealed class KnownDeviceStore(ISecretVault vault)
{
    private const string StorageKey = "lanpad.controller.devices";
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();

    public IReadOnlyList<KnownDevice> List()
    {
        lock (_gate)
        {
            return Load()
                .OrderByDescending(d => d.LastSeen)
                .Select(d => d.Clone())
                .ToArray();
        }
    }

    public KnownDevice? FindByFingerprint(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
        {
            return null;
        }

        lock (_gate)
        {
            return Load().FirstOrDefault(d => string.Equals(d.Fingerprint, fingerprint, StringComparison.Ordinal))?.Clone();
        }
    }

    public KnownDevice? FindForEndpoint(string ip, int port, string? fingerprint = null)
    {
        lock (_gate)
        {
            var devices = Load();
            return (devices.FirstOrDefault(d => !string.IsNullOrWhiteSpace(fingerprint)
                                                 && string.Equals(d.Fingerprint, fingerprint, StringComparison.Ordinal))
                    ?? devices.FirstOrDefault(d => string.Equals(d.Ip, ip, StringComparison.Ordinal) && d.Port == port))?.Clone();
        }
    }

    public KnownDevice SavePaired(string hostName, string? fingerprint, string? mac, string ip, int port, string secretBase64)
    {
        lock (_gate)
        {
            var devices = Load();
            var key = !string.IsNullOrWhiteSpace(fingerprint) ? fingerprint! : $"{ip}:{port}";
            var device = devices.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.Ordinal))
                         ?? devices.FirstOrDefault(d => string.Equals(d.Fingerprint, fingerprint, StringComparison.Ordinal))
                         ?? new KnownDevice { Key = key };

            device.Key = key;
            device.Name = string.IsNullOrWhiteSpace(hostName) ? device.Name : hostName;
            device.Fingerprint = string.IsNullOrWhiteSpace(fingerprint) ? device.Fingerprint : fingerprint;
            device.Ip = ip;
            device.Port = port;
            device.Mac = string.IsNullOrWhiteSpace(mac) ? device.Mac : mac;
            device.SecretProtected = vault.Protect(secretBase64);
            device.LastSeen = DateTimeOffset.UtcNow;
            devices.RemoveAll(d => string.Equals(d.Key, device.Key, StringComparison.Ordinal) && !ReferenceEquals(d, device));
            if (!devices.Contains(device))
            {
                devices.Add(device);
            }

            Persist(devices);
            return device.Clone();
        }
    }

    public void RecordSeen(KnownDevice device, string? hostName, string ip, int port, string? mac = null)
    {
        lock (_gate)
        {
            var devices = Load();
            var existing = devices.FirstOrDefault(d => string.Equals(d.Key, device.Key, StringComparison.Ordinal));
            if (existing is null)
            {
                return;
            }

            existing.Name = string.IsNullOrWhiteSpace(hostName) ? existing.Name : hostName;
            existing.Ip = ip;
            existing.Port = port;
            existing.Mac = string.IsNullOrWhiteSpace(mac) ? existing.Mac : mac;
            existing.LastSeen = DateTimeOffset.UtcNow;
            Persist(devices);
        }
    }

    public byte[]? GetSecret(KnownDevice device)
    {
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(device.SecretProtected))
            {
                return null;
            }

            try
            {
                var secretBase64 = vault.Unprotect(device.SecretProtected);
                return Convert.FromBase64String(secretBase64);
            }
            catch (Exception ex) when (ex is Java.Security.GeneralSecurityException or FormatException or ArgumentException)
            {
                RemoveSecret(device.Key);
                return null;
            }
        }
    }

    public void RemoveSecret(string key)
    {
        lock (_gate)
        {
            var devices = Load();
            var device = devices.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.Ordinal));
            if (device is not null)
            {
                device.SecretProtected = null;
                Persist(devices);
            }
        }
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            var devices = Load();
            devices.RemoveAll(d => string.Equals(d.Key, key, StringComparison.Ordinal));
            Persist(devices);
        }
    }

    private static List<KnownDevice> Load()
    {
        var json = Preferences.Default.Get(StorageKey, string.Empty);
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<KnownDevice>>(json, Options) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void Persist(List<KnownDevice> devices)
        => Preferences.Default.Set(StorageKey, JsonSerializer.Serialize(devices, Options));
}
