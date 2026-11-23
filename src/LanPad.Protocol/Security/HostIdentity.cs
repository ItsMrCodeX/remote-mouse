using System.Security.Cryptography;
using System.Text;

namespace LanPad.Protocol.Security;

/// <summary>
/// Identidad local del receptor. La huella se puede mostrar antes de emparejar.
/// </summary>
public sealed record HostIdentity(string DeviceId, byte[] HostKey, DateTimeOffset CreatedAt)
{
    public string Fingerprint
    {
        get
        {
            var id = Encoding.UTF8.GetBytes(DeviceId);
            var material = new byte[id.Length + HostKey.Length];
            HostKey.CopyTo(material, 0);
            id.CopyTo(material, HostKey.Length);
            var hash = SHA256.HashData(material);
            return Convert.ToHexString(hash.AsSpan(0, 8));
        }
    }

    public static HostIdentity CreateNew()
        => new(Guid.NewGuid().ToString(), RandomNumberGenerator.GetBytes(32), DateTimeOffset.UtcNow);

    public bool IsValid()
        => !string.IsNullOrWhiteSpace(DeviceId) && HostKey.Length == 32;
}
