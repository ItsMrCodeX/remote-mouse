using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using LanPad.Protocol.Network;

namespace LanPad.Protocol.Discovery;

/// <summary>
/// Descubre receptores. Abre un socket por IPv4 local y lo ata a esa dirección:
/// así la interfaz de salida la decide la IP, no el tipo de adaptador.
/// </summary>
public sealed class DiscoveryClient(NetworkInventory? inventory = null, Func<NetworkAddressInfo, bool>? addressFilter = null)
{
    public static readonly TimeSpan DefaultBroadcastWindow = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultMulticastWindow = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan RepeatInterval = TimeSpan.FromMilliseconds(500);

    private readonly NetworkInventory _inventory = inventory ?? new NetworkInventory();
    private readonly Func<NetworkAddressInfo, bool>? _addressFilter = addressFilter;

    public async Task<IReadOnlyList<DiscoveryOffer>> ScanAsync(
        Action<DiscoveryOffer>? onOffer = null,
        TimeSpan? broadcastWindow = null,
        TimeSpan? multicastWindow = null,
        int port = DiscoveryProtocol.Port,
        CancellationToken cancellationToken = default)
    {
        var addresses = _inventory.GetAddresses()
            .Where(a => a.IsUp && (_addressFilter?.Invoke(a) ?? true))
            .ToArray();
        if (addresses.Length == 0)
        {
            return [];
        }

        var found = new ConcurrentDictionary<string, DiscoveryOffer>(StringComparer.Ordinal);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var sockets = new List<UdpClient>();
        var receivers = new List<Task>();

        try
        {
            foreach (var address in addresses)
            {
                var udp = new UdpClient(new IPEndPoint(address.Address, 0))
                {
                    EnableBroadcast = true
                };
                sockets.Add(udp);
                receivers.Add(ReceiveLoopAsync(udp, found, onOffer, linked.Token));
            }

            var request = DiscoveryProtocol.Serialize(DiscoveryProtocol.CreateRequest());
            var broadcastTargets = BuildTargets(addresses, port);
            var multicastTarget = new IPEndPoint(IPAddress.Parse(DiscoveryProtocol.MulticastAddress), port);
            var window = broadcastWindow ?? DefaultBroadcastWindow;

            await SendRoundsAsync(sockets, request, broadcastTargets, window, linked.Token).ConfigureAwait(false);
            if (found.IsEmpty)
            {
                await SendRoundsAsync(sockets, request, [multicastTarget], multicastWindow ?? DefaultMulticastWindow, linked.Token)
                    .ConfigureAwait(false);
            }
        }
        catch (SocketException)
        {
            // Sin interfaces utilizables o broadcast bloqueado: se devuelve lo encontrado.
        }
        finally
        {
            await linked.CancelAsync().ConfigureAwait(false);
            foreach (var receiver in receivers)
            {
                try
                {
                    await receiver.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (ObjectDisposedException)
                {
                }
            }

            foreach (var udp in sockets)
            {
                udp.Dispose();
            }
        }

        return found.Values
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.Ip, StringComparer.Ordinal)
            .ToArray();
    }

    private static IReadOnlyList<IPEndPoint> BuildTargets(IReadOnlyList<NetworkAddressInfo> addresses, int port)
    {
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

    private static async Task SendRoundsAsync(        IReadOnlyList<UdpClient> sockets,
        byte[] request,
        IReadOnlyList<IPEndPoint> targets,
        TimeSpan window,
        CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        while (DateTimeOffset.UtcNow - started < window && !cancellationToken.IsCancellationRequested)
        {
            foreach (var udp in sockets)
            {
                foreach (var target in targets)
                {
                    try
                    {
                        await udp.SendAsync(request, target, cancellationToken).ConfigureAwait(false);
                    }
                    catch (SocketException)
                    {
                        // Un destino inalcanzable no cancela el resto de la ronda.
                    }
                }
            }

            var remaining = window - (DateTimeOffset.UtcNow - started);
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < RepeatInterval ? remaining : RepeatInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task ReceiveLoopAsync(
        UdpClient udp,
        ConcurrentDictionary<string, DiscoveryOffer> found,
        Action<DiscoveryOffer>? onOffer,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            if (!DiscoveryProtocol.TryParseOffer(result.Buffer, out var offer) || offer is null)
            {
                continue;
            }

            var sourceIp = (result.RemoteEndPoint.Address.ToString());
            var effectiveIp = offer.Ip ?? sourceIp;
            var key = $"{effectiveIp}:{offer.Port}:{offer.Fp}";
            var normalized = offer with { Ip = effectiveIp };
            if (found.TryAdd(key, normalized))
            {
                onOffer?.Invoke(normalized);
            }
        }
    }
}
