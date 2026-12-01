using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace LanPad.Protocol.Network;

public sealed record RawUnicastAddress(IPAddress Address, IPAddress Mask);

public sealed record RawNetworkInterface(
    string Id,
    string Name,
    string Description,
    NetworkInterfaceType Type,
    OperationalStatus Status,
    IReadOnlyList<RawUnicastAddress> UnicastAddresses,
    string? Mac = null);

public interface INetworkInterfaceSource
{
    IReadOnlyList<RawNetworkInterface> Read();
}

public sealed class SystemNetworkInterfaceSource : INetworkInterfaceSource
{
    public IReadOnlyList<RawNetworkInterface> Read()
    {
        var result = new List<RawNetworkInterface>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                var properties = nic.GetIPProperties();
                var addresses = properties.UnicastAddresses
                    .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                    .Select(u => new RawUnicastAddress(u.Address, u.IPv4Mask ?? IPAddress.Parse("255.255.255.0")))
                    .ToArray();

                result.Add(new RawNetworkInterface(
                    nic.Id,
                    nic.Name,
                    nic.Description,
                    nic.NetworkInterfaceType,
                    nic.OperationalStatus,
                    addresses,
                    nic.GetPhysicalAddress().ToString()));
            }
            catch (NetworkInformationException)
            {
                // Un adaptador que desaparece mientras se enumera no debe tumbar el resto.
            }
        }

        return result;
    }
}

public static class VirtualAdapterClassifier
{
    private static readonly string[] Patrones =
    [
        "vethernet", "hyper-v", "wsl", "docker", "tap-", "tap ", "tap_", "tailscale", "zerotier",
        "loopback", "vmware", "virtualbox", "vbox", "bluetooth", "npcap", "pseudo", "wireguard",
        "openvpn", "fortinet", "cisco anyconnect", "juniper", "pangp", "tap-win32"
    ];

    public static bool IsVirtual(RawNetworkInterface nic)
    {
        if (nic.Type is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
        {
            return true;
        }

        var texto = $"{nic.Name} {nic.Description}".ToLowerInvariant();
        return Patrones.Any(texto.Contains);
    }
}

public sealed record NetworkAddressInfo(
    string InterfaceId,
    string InterfaceName,
    string Description,
    NetworkInterfaceType Type,
    OperationalStatus Status,
    IPAddress Address,
    int PrefixLength,
    IPAddress? Broadcast,
    bool IsVirtual,
    string? Mac = null)
{
    public string Label => IsVirtual ? $"{InterfaceName} (virtual)" : InterfaceName;
    public bool IsUp => Status == OperationalStatus.Up;
    public string Endpoint(int port) => $"{Address}:{port}";
}

public sealed class NetworkInventory(INetworkInterfaceSource? source = null)
{
    public const int DiscoveryPort = 47821;
    private readonly INetworkInterfaceSource _source = source ?? new SystemNetworkInterfaceSource();

    public IReadOnlyList<NetworkAddressInfo> GetAddresses()
    {
        var result = new List<NetworkAddressInfo>();
        foreach (var nic in _source.Read())
        {
            var isVirtual = VirtualAdapterClassifier.IsVirtual(nic);
            foreach (var unicast in nic.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork
                    || IPAddress.IsLoopback(unicast.Address))
                {
                    continue;
                }

                var prefix = PrefixLength(unicast.Mask);
                result.Add(new NetworkAddressInfo(
                    nic.Id,
                    nic.Name,
                    nic.Description,
                    nic.Type,
                    nic.Status,
                    unicast.Address,
                    prefix,
                    ComputeBroadcast(unicast.Address, prefix),
                    isVirtual,
                    nic.Mac));
            }
        }

        return result
            .OrderBy(a => a.IsVirtual)
            .ThenBy(a => a.InterfaceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Address.ToString(), StringComparer.Ordinal)
            .ToArray();
    }

    public IReadOnlyList<IPEndPoint> BuildBroadcastTargets(int port = DiscoveryPort)
    {
        var addresses = GetAddresses().Where(a => a.IsUp).ToArray();
        if (addresses.Length == 0)
        {
            return [];
        }

        var targets = new List<IPEndPoint> { new(IPAddress.Broadcast, port) };
        foreach (var address in addresses.Where(a => a.Broadcast is not null))
        {
            var endpoint = new IPEndPoint(address.Broadcast!, port);
            if (!targets.Contains(endpoint))
            {
                targets.Add(endpoint);
            }
        }

        return targets;
    }

    public static int PrefixLength(IPAddress mask)
    {
        var count = 0;
        foreach (var b in mask.GetAddressBytes())
        {
            count += System.Numerics.BitOperations.PopCount(b);
        }

        return count;
    }

    public static IPAddress? ComputeBroadcast(IPAddress address, int prefixLength)
    {
        if (prefixLength is < 0 or > 32)
        {
            return null;
        }

        var ip = address.GetAddressBytes();
        var mask = PrefixToMask(prefixLength);
        var broadcast = new byte[4];
        for (var i = 0; i < 4; i++)
        {
            broadcast[i] = (byte)(ip[i] | (byte)~mask[i]);
        }

        return new IPAddress(broadcast);
    }

    public static bool SameSubnet(IPAddress a, IPAddress b, int prefixLength)
    {
        if (a.AddressFamily != AddressFamily.InterNetwork || b.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        var mask = PrefixToMask(prefixLength);
        var aa = a.GetAddressBytes();
        var bb = b.GetAddressBytes();
        for (var i = 0; i < 4; i++)
        {
            if ((aa[i] & mask[i]) != (bb[i] & mask[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static byte[] PrefixToMask(int prefixLength)
    {
        var mask = new byte[4];
        for (var i = 0; i < prefixLength; i++)
        {
            mask[i / 8] |= (byte)(0x80 >> (i % 8));
        }

        return mask;
    }
}

public static class LocalAddressResolver
{
    /// <summary>
    /// Si el paquete trae la IP de destino (IP_PKTINFO), esa es la buena.
    /// Si no, se busca una IP local en la misma subred que el cliente.
    /// </summary>
    public static IPAddress? ResolveAdvertisedAddress(
        IPAddress packetDestination,
        IReadOnlyList<NetworkAddressInfo> localAddresses,
        IPAddress remoteAddress)
    {
        if (packetDestination.AddressFamily == AddressFamily.InterNetwork
            && !packetDestination.Equals(IPAddress.Any)
            && !packetDestination.Equals(IPAddress.None)
            && (IPAddress.IsLoopback(packetDestination)
                || localAddresses.Any(a => a.IsUp && a.Address.Equals(packetDestination))))
        {
            return packetDestination;
        }

        var sameSubnet = localAddresses.FirstOrDefault(a =>
            a.IsUp && NetworkInventory.SameSubnet(a.Address, remoteAddress, a.PrefixLength));
        if (sameSubnet is not null)
        {
            return sameSubnet.Address;
        }

        return localAddresses
            .FirstOrDefault(a => a.IsUp && !a.IsVirtual && !a.Address.Equals(IPAddress.Any))?.Address
            ?? localAddresses.FirstOrDefault(a => a.IsUp)?.Address;
    }
}

