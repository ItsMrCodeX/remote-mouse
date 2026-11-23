using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LanPad.Protocol.Security;

namespace LanPad.Receiver.Services;

public sealed class HostIdentityStore
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public async Task<HostIdentity> LoadOrCreateAsync(CancellationToken cancellationToken = default)
    {
        LanPadPaths.Ensure();
        if (File.Exists(LanPadPaths.IdentityFile))
        {
            try
            {
                await using var stream = File.OpenRead(LanPadPaths.IdentityFile);
                var dto = await JsonSerializer.DeserializeAsync<IdentityDto>(stream, Options, cancellationToken)
                    .ConfigureAwait(false);
                if (dto is not null)
                {
                    var identity = new HostIdentity(dto.DeviceId, Convert.FromBase64String(dto.HostKey), dto.CreatedAt);
                    if (identity.IsValid())
                    {
                        return identity;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or FormatException)
            {
                // Identidad corrupta: se genera otra. La huella cambia, como debe.
            }
        }

        var created = HostIdentity.CreateNew();
        await SaveAsync(created, cancellationToken).ConfigureAwait(false);
        return created;
    }

    public async Task SaveAsync(HostIdentity identity, CancellationToken cancellationToken = default)
    {
        LanPadPaths.Ensure();
        var dto = new IdentityDto(identity.DeviceId, Convert.ToBase64String(identity.HostKey), identity.CreatedAt);
        var temp = LanPadPaths.IdentityFile + ".tmp";
        await using (var stream = File.Create(temp))
        {
            await JsonSerializer.SerializeAsync(stream, dto, Options, cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, LanPadPaths.IdentityFile, overwrite: true);
    }

    private sealed record IdentityDto(string DeviceId, string HostKey, DateTimeOffset CreatedAt);
}

/// <summary>
/// Identidad estable. No es un secreto y no se usa para autenticar frames.
/// </summary>
public static class HostFingerprint
{
    public static string Of(HostIdentity identity) => identity.Fingerprint;
}

internal static class Alphabets
{
    public static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes);
}
