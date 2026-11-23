using LanPad.Protocol.Framing;
using LanPad.Protocol.Messages;
using LanPad.Protocol.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class SecureChannelTests
{
    private static readonly byte[] Secret = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] SessionNonce = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();

    private static (SecureFrameCodec Client, SecureFrameCodec Server) CreatePair()
        => (new SecureFrameCodec(Secret, SessionNonce, isClient: true),
            new SecureFrameCodec(Secret, SessionNonce, isClient: false));

    [TestMethod]
    public void Un_mensaje_cifrado_hace_round_trip_entre_cliente_y_servidor()
    {
        var (client, server) = CreatePair();
        var original = new TextMessage("pingüino con tilde");

        var frame = client.SealMessage(original);
        var recuperado = (TextMessage)server.OpenMessage(frame.Frame);

        Assert.AreEqual(original.Utf8, recuperado.Utf8);
        Assert.AreEqual(0u, frame.Seq);
        Assert.AreEqual(0ul, frame.Counter);
    }

    [TestMethod]
    public void El_contador_y_el_seq_avanzan_en_cada_frame()
    {
        var (client, server) = CreatePair();
        var first = client.SealMessage(new PointerMoveMessage(1, 2, false));
        var second = client.SealMessage(new PointerMoveMessage(3, 4, false));

        server.OpenMessage(first.Frame);
        server.OpenMessage(second.Frame);

        Assert.AreEqual(1ul, second.Counter);
        Assert.AreEqual(1u, second.Seq);
    }

    [TestMethod]
    public void Un_byte_manipulado_falla_y_no_avanza_el_contador()
    {
        var (client, server) = CreatePair();
        var frame = client.SealMessage(new PointerMoveMessage(1, 2, false));
        frame.Payload[^1] ^= 0x01;

        Assert.ThrowsExactly<SecureChannelException>(() => server.OpenMessage(frame.Frame));

        var siguiente = client.SealMessage(new PointerMoveMessage(3, 4, false));
        var abierto = server.OpenMessage(siguiente.Frame);
        Assert.IsInstanceOfType<PointerMoveMessage>(abierto);
    }

    [TestMethod]
    public void Un_frame_repetido_se_rechaza()
    {
        var (client, server) = CreatePair();
        var frame = client.SealMessage(new PingMessage(1));
        server.OpenMessage(frame.Frame);

        Assert.ThrowsExactly<ReplayDetectedException>(() => server.OpenMessage(frame.Frame));
    }

    [TestMethod]
    public void Un_frame_anterior_tambien_se_rechaza()
    {
        var (client, server) = CreatePair();
        var first = client.SealMessage(new PingMessage(1));
        var second = client.SealMessage(new PingMessage(2));
        server.OpenMessage(second.Frame);

        Assert.ThrowsExactly<ReplayDetectedException>(() => server.OpenMessage(first.Frame));
    }

    [TestMethod]
    public void Una_sesion_distinta_no_acepta_el_frame_aunque_sea_el_primero()
    {
        var client = new SecureFrameCodec(Secret, SessionNonce, isClient: true);
        var otherNonce = SessionNonce.ToArray();
        otherNonce[0] ^= 0xFF;
        var server = new SecureFrameCodec(Secret, otherNonce, isClient: false);

        var frame = client.SealMessage(new PingMessage(9));
        Assert.ThrowsExactly<SecureChannelException>(() => server.OpenMessage(frame.Frame));
    }

    [TestMethod]
    public void Reflejar_el_frame_hacia_el_mismo_lado_falla()
    {
        var (client, _) = CreatePair();
        var frame = client.SealMessage(new PingMessage(1));

        Assert.ThrowsExactly<SecureChannelException>(() => client.OpenMessage(frame.Frame));
    }

    [TestMethod]
    public void Un_payload_demasiado_grande_no_se_cifra()
    {
        var (client, _) = CreatePair();
        var tooBig = new byte[FrameCodec.MaxPayloadLength - SecureFrameCodec.Overhead + 1];
        Assert.ThrowsExactly<FrameTooLargeException>(() => client.Seal(tooBig));
    }

    [TestMethod]
    public void Dos_sesiones_con_el_mismo_nonce_no_repiten_el_mismo_cifrado()
    {
        var a = new SecureFrameCodec(Secret, SessionNonce, isClient: true);
        var b = new SecureFrameCodec(Secret, SessionNonce, isClient: true);

        var frameA = a.SealMessage(new TextMessage("hola"));
        var frameB = b.SealMessage(new TextMessage("hola"));

        CollectionAssert.AreNotEqual(frameA.Payload, frameB.Payload);
    }
}

