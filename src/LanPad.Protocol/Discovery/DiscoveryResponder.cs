using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using LanPad.Protocol.Network;

namespace LanPad.Protocol.Discovery;

/// <summary>
/// Escucha en UDP 47821 y contesta por el mismo socket. La IP que anuncia es la del
/// paquete entrante, no la primera de la lista.
/// </summary>
public sealed class DiscoveryResponder
{
    private readonly Func<DiscoveryOffer> _offerFactory;
    private readonly NetworkInventory _inventory;
    private readonly int _port;
    private readonly ConcurrentBag<IPAddress> _joinedGroups = [];
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public DiscoveryResponder(Func<DiscoveryOffer> offerFactory, NetworkInventory inventory, int port = DiscoveryProtocol.Port)
    {
        _offerFactory = offerFactory;
        _inventory = inventory;
        _port = port;
    }

    public Task Ready => _ready.Task;

    public event Action<Exception>? Error;

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        socket.EnableBroadcast = true;
        socket.Bind(new IPEndPoint(IPAddress.Any, _port));

        var packetInfo = TryEnablePacketInformation(socket);
        JoinMulticast(socket);
        _ready.TrySetResult();

        var buffer = new byte[2048];
        EndPoint remote = new IPEndPoint(IPAddress.Any, 0);

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var result = packetInfo
                    ? await socket.ReceiveMessageFromAsync(buffer, SocketFlags.None, remote, cancellationToken).ConfigureAwait(false)
                    : await ReceiveWithoutPacketInfoAsync(socket, buffer, remote, cancellationToken).ConfigureAwait(false);

                var remoteIp = result.RemoteEndPoint as IPEndPoint;
                if (remoteIp is null || !DiscoveryProtocol.TryParseRequest(buffer.AsSpan(0, result.ReceivedBytes), out _))
                {
                    continue;
                }

                var enteredOn = packetInfo ? result.PacketInformation.Address : IPAddress.Any;
                var local = LocalAddressResolver.ResolveAdvertisedAddress(enteredOn, _inventory.GetAddresses(), remoteIp.Address);
                var baseOffer = _offerFactory();
                var offer = baseOffer with { Ip = local?.ToString() };

                var response = DiscoveryProtocol.Serialize(offer);
                await socket.SendToAsync(response, SocketFlags.None, result.RemoteEndPoint, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (SocketException ex) when (cancellationToken.IsCancellationRequested)
            {
                _ = ex;
                break;
            }
            catch (Exception ex)
            {
                Error?.Invoke(ex);
            }
        }
    }

    private async ValueTask<SocketReceiveMessageFromResult> ReceiveWithoutPacketInfoAsync(
        Socket socket,
        byte[] buffer,
        EndPoint remote,
        CancellationToken cancellationToken)
    {
        var received = await socket.ReceiveFromAsync(buffer, SocketFlags.None, remote, cancellationToken).ConfigureAwait(false);
        return new SocketReceiveMessageFromResult
        {
            ReceivedBytes = received.ReceivedBytes,
            RemoteEndPoint = received.RemoteEndPoint,
            PacketInformation = default
        };
    }

    private static bool TryEnablePacketInformation(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.PacketInformation, true);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
    }

    private void JoinMulticast(Socket socket)
    {
        var group = IPAddress.Parse(DiscoveryProtocol.MulticastAddress);
        foreach (var address in _inventory.GetAddresses().Where(a => a.IsUp))
        {
            try
            {
                socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership,
                    new MulticastOption(group, address.Address));
                _joinedGroups.Add(address.Address);
            }
            catch (SocketException)
            {
                // Un adaptador puede no soportar multicast. El resto sigue funcionando.
            }
        }
    }
}

