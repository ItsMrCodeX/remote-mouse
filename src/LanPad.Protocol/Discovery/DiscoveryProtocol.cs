using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LanPad.Protocol.Discovery;

public sealed record DiscoveryRequest(int V, string T, string Nonce);

public sealed record DiscoveryOffer(
    int V,
    string T,
    string Name,
    int Port,
    bool Paired,
    string Fp,
    string? Ip = null,
    string? Mac = null,
    bool PublicFirewall = false);

public static class DiscoveryProtocol
{
    public const int Version = 1;
    public const int Port = 47821;
    public const string MulticastAddress = "239.255.42.99";
    public const string DiscoverType = "discover";
    public const string OfferType = "offer";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static DiscoveryRequest CreateRequest()
        => new(Version, DiscoverType, Convert.ToBase64String(RandomNumberGenerator.GetBytes(8)));

    public static byte[] Serialize(DiscoveryRequest request)
        => JsonSerializer.SerializeToUtf8Bytes(request, JsonOptions);

    public static byte[] Serialize(DiscoveryOffer offer)
        => JsonSerializer.SerializeToUtf8Bytes(offer, JsonOptions);

    public static bool TryParseRequest(ReadOnlySpan<byte> payload, out DiscoveryRequest? request)
    {
        request = null;
        try
        {
            var parsed = JsonSerializer.Deserialize<DiscoveryRequest>(payload, JsonOptions);
            if (parsed is null
                || parsed.V != Version
                || parsed.T != DiscoverType
                || string.IsNullOrWhiteSpace(parsed.Nonce)
                || !IsEightByteBase64(parsed.Nonce))
            {
                return false;
            }

            request = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public static bool TryParseOffer(ReadOnlySpan<byte> payload, out DiscoveryOffer? offer)
    {
        offer = null;
        try
        {
            var parsed = JsonSerializer.Deserialize<DiscoveryOffer>(payload, JsonOptions);
            if (parsed is null
                || parsed.V != Version
                || parsed.T != OfferType
                || string.IsNullOrWhiteSpace(parsed.Name)
                || parsed.Port is < 1 or > 65535
                || string.IsNullOrWhiteSpace(parsed.Fp))
            {
                return false;
            }

            if (parsed.Ip is not null && (!IPAddress.TryParse(parsed.Ip, out var ip)
                || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork))
            {
                return false;
            }

            offer = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsEightByteBase64(string value)
    {
        Span<byte> buffer = stackalloc byte[16];
        return Convert.TryFromBase64String(value, buffer, out var written) && written == 8;
    }
}

