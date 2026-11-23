namespace LanPad.Protocol.Power;

public static class WakeOnLan
{
    public const int DefaultPort = 9;

    /// <summary>
    /// 6 bytes 0xFF + 16 repeticiones de la MAC. Total: 102 bytes.
    /// Acepta AA:BB:CC:DD:EE:FF, AA-BB-..., AABBCCDDEEFF y separadores con espacios.
    /// </summary>
    public static byte[] BuildMagicPacket(string mac)
    {
        var macBytes = ParseMac(mac);
        var packet = new byte[6 + (16 * 6)];
        packet.AsSpan(0, 6).Fill(0xFF);
        for (var i = 0; i < 16; i++)
        {
            macBytes.CopyTo(packet, 6 + (i * 6));
        }

        return packet;
    }

    /// <summary>
    /// Envía el magic packet por broadcast y, si hay IP conocida, también por unicast.
    /// El socket lo crea la app para poder atarlo antes a la red local en Android.
    /// </summary>
    public static async Task SendAsync(
        System.Net.Sockets.UdpClient udp,
        string mac,
        System.Net.IPAddress? unicast,
        int port = DefaultPort,
        CancellationToken cancellationToken = default)
    {
        var packet = BuildMagicPacket(mac);
        udp.EnableBroadcast = true;
        await udp.SendAsync(packet, new System.Net.IPEndPoint(System.Net.IPAddress.Broadcast, port), cancellationToken)
            .ConfigureAwait(false);

        if (unicast is not null)
        {
            await udp.SendAsync(packet, new System.Net.IPEndPoint(unicast, port), cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public static byte[] ParseMac(string mac)
    {
        var clean = mac
            .Replace(":", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .Replace(".", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal);

        if (clean.Length != 12 || !clean.All(Uri.IsHexDigit))
        {
            throw new FormatException("La MAC debe tener 12 dígitos hexadecimales.");
        }

        var bytes = new byte[6];
        for (var i = 0; i < 6; i++)
        {
            bytes[i] = Convert.ToByte(clean.Substring(i * 2, 2), 16);
        }

        return bytes;
    }
}
