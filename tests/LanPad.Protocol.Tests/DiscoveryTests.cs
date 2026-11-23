using System.Net;
using System.Net.Sockets;
using LanPad.Protocol.Discovery;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class DiscoveryTests
{
    [TestMethod]
    public void La_peticion_lleva_version_1_y_un_nonce_de_8_bytes()
    {
        var request = DiscoveryProtocol.CreateRequest();
        var bytes = DiscoveryProtocol.Serialize(request);

        Assert.AreEqual(1, request.V);
        Assert.AreEqual("discover", request.T);
        Assert.AreEqual(8, Convert.FromBase64String(request.Nonce).Length);
        Assert.IsTrue(DiscoveryProtocol.TryParseRequest(bytes, out var parsed));
        Assert.AreEqual(request.Nonce, parsed!.Nonce);
    }

    [TestMethod]
    public void Una_oferta_valida_se_acepta_y_conserva_la_ip()
    {
        const string json = """
            {"v":1,"t":"offer","name":"PC-Salon","port":47820,"paired":true,"fp":"AB12CD34","ip":"192.168.1.10"}
            """;

        Assert.IsTrue(DiscoveryProtocol.TryParseOffer(System.Text.Encoding.UTF8.GetBytes(json), out var offer));
        Assert.AreEqual("PC-Salon", offer!.Name);
        Assert.AreEqual(47820, offer.Port);
        Assert.IsTrue(offer.Paired);
        Assert.AreEqual("192.168.1.10", offer.Ip);
    }

    [TestMethod]
    public void Una_oferta_con_version_2_se_iguala()
    {
        var json = """{"v":2,"t":"offer","name":"PC","port":47820,"paired":false,"fp":"AA"}"""u8;
        Assert.IsFalse(DiscoveryProtocol.TryParseOffer(json, out _));
    }

    [TestMethod]
    [DataRow("""{"v":1,"t":"offer","name":"","port":47820,"paired":false,"fp":"AA"}""")]
    [DataRow("""{"v":1,"t":"offer","name":"PC","port":0,"paired":false,"fp":"AA"}""")]
    [DataRow("""{"v":1,"t":"offer","name":"PC","port":47820,"paired":false,"fp":""}""")]
    [DataRow("""{"v":1,"t":"otro","name":"PC","port":47820,"paired":false,"fp":"AA"}""")]
    [DataRow("no es json")]
    public void Una_oferta_incompleta_o_corrupta_se_descarta(string json)
    {
        Assert.IsFalse(DiscoveryProtocol.TryParseOffer(System.Text.Encoding.UTF8.GetBytes(json), out _));
    }

    [TestMethod]
    public async Task El_receptor_contesta_por_el_mismo_socket_y_anuncia_la_ip_de_entrada()
    {
        const int port = 47839;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var responder = new DiscoveryResponder(
            () => new DiscoveryOffer(1, "offer", "PC-Test", 47820, false, "ABCDEF12"),
            new Protocol.Network.NetworkInventory(),
            port);
        var responderTask = Task.Run(() => responder.RunAsync(cts.Token), cts.Token);
        await responder.Ready.WaitAsync(TimeSpan.FromSeconds(5), cts.Token);

        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var request = DiscoveryProtocol.Serialize(DiscoveryProtocol.CreateRequest());
        await client.SendAsync(request, new IPEndPoint(IPAddress.Loopback, port), cts.Token);

        var response = await client.ReceiveAsync(cts.Token);
        await cts.CancelAsync();
        try
        {
            await responderTask;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.IsTrue(DiscoveryProtocol.TryParseOffer(response.Buffer, out var offer));
        Assert.AreEqual("PC-Test", offer!.Name);
        Assert.AreEqual(port, response.RemoteEndPoint.Port);
        Assert.AreEqual("127.0.0.1", offer.Ip);
    }
}

