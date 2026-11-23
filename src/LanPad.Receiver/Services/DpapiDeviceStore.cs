using System.Text.Json;
using LanPad.Protocol.Server;

namespace LanPad.Receiver.Services;

/// <summary>
/// devices.json solo guarda el secreto envuelto por DPAPI. Si un registro no se puede
/// descifrar, se ignora: ese dispositivo tendrá que emparejarse otra vez.
/// </summary>
public sealed class DpapiDeviceStore(ISecretProtector protector) : IPairedDeviceStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<PairedDevice?> FindAsync(string deviceId, CancellationToken cancellationToken)
    {
        var devices = await ReadAllAsync(cancellationToken).ConfigureAwait(false);
        return devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.Ordinal));
    }

    public async Task SaveAsync(PairedDevice device, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var devices = await ReadAllAsync(cancellationToken).ConfigureAwait(false);
            var list = devices
                .Where(d => !string.Equals(d.DeviceId, device.DeviceId, StringComparison.Ordinal))
                .Append(device)
                .OrderBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            await WriteAllAsync(list, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RevokeAsync(string deviceId, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var devices = await ReadAllAsync(cancellationToken).ConfigureAwait(false);
            await WriteAllAsync(
                devices.Where(d => !string.Equals(d.DeviceId, deviceId, StringComparison.Ordinal)).ToArray(),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<IReadOnlyList<PairedDevice>> ListAsync(CancellationToken cancellationToken)
        => ReadAllAsync(cancellationToken);

    private async Task<IReadOnlyList<PairedDevice>> ReadAllAsync(CancellationToken cancellationToken)
    {
        LanPadPaths.Ensure();
        if (!File.Exists(LanPadPaths.DevicesFile))
        {
            return [];
        }

        List<DeviceDto>? dtos;
        try
        {
            await using var stream = File.OpenRead(LanPadPaths.DevicesFile);
            dtos = await JsonSerializer.DeserializeAsync<List<DeviceDto>>(stream, Options, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return [];
        }

        var result = new List<PairedDevice>();
        foreach (var dto in dtos ?? [])
        {
            try
            {
                var secret = protector.Unprotect(dto.SecretProtected);
                if (secret.Length == 32)
                {
                    result.Add(new PairedDevice(dto.DeviceId, dto.DeviceName, secret, dto.PairedAt, dto.LastSeen, dto.LastIp));
                }
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException or System.ComponentModel.Win32Exception)
            {
                // Un registro corrupto no bloquea a los demás.
            }
        }

        return result;
    }

    private async Task WriteAllAsync(IReadOnlyList<PairedDevice> devices, CancellationToken cancellationToken)
    {
        LanPadPaths.Ensure();
        var dtos = devices.Select(d => new DeviceDto(
            d.DeviceId,
            d.DeviceName,
            protector.Protect(d.Secret),
            d.PairedAt,
            d.LastSeen,
            d.LastIp)).ToArray();

        var temp = LanPadPaths.DevicesFile + ".tmp";
        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, dtos, Options, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, LanPadPaths.DevicesFile, overwrite: true);
    }

    private sealed record DeviceDto(
        string DeviceId,
        string DeviceName,
        string SecretProtected,
        DateTimeOffset PairedAt,
        DateTimeOffset LastSeen,
        string? LastIp);
}
