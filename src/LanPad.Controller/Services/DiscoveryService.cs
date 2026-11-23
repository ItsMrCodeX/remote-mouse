using LanPad.Controller.Platforms;
using LanPad.Protocol.Discovery;
using LanPad.Protocol.Network;

namespace LanPad.Controller.Services;

public sealed class DiscoveryService(
    NetworkInventory inventory,
    AndroidNetworkBinder networkBinder)
{
    public async Task<IReadOnlyList<DiscoveryOffer>> ScanAsync(
        Action<DiscoveryOffer>? onOffer,
        CancellationToken cancellationToken = default)
    {
        if (!networkBinder.HasLocalNetwork)
        {
            return [];
        }

        using var multicast = networkBinder.AcquireMulticastLock();
        var interfaceName = networkBinder.InterfaceName;
        var client = new DiscoveryClient(
            inventory,
            address => string.IsNullOrWhiteSpace(interfaceName)
                       || string.Equals(address.InterfaceName, interfaceName, StringComparison.OrdinalIgnoreCase));

        return await client.ScanAsync(onOffer, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
