using LanPad.Protocol.Framing;
using LanPad.Protocol.Messages;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace LanPad.Protocol.Tests;

[TestClass]
public sealed class MessageTests
{
    public static IEnumerable<object[]> Mensajes()
    {
        yield return [new HelloMessage(1, "dev-1", "Pixel", "bm9uY2U=")];
        yield return [new PairRequiredMessage("c2VydmVy", 300)];
        yield return [new PairRequestMessage("bm9uY2U=", "Y2lwaGVy")];
        yield return [new PairOkMessage("bm9uY2U=", "Y2lwaGVy")];
        yield return [new AuthChallengeMessage("c2VydmVy")];
        yield return [new ReadyMessage(123456)];
        yield return [new AuthOkMessage(98765, "PC-Salon", 1)];
        yield return [new RejectMessage("pin_incorrect", 4, 0, "PIN incorrecto")];
        yield return [new PointerMoveMessage(12.5, -3.25, false)];
        yield return [new PointerButtonMessage("right", true)];
        yield return [new PointerScrollMessage(0, 2.5)];
        yield return [new KeyMessage(0x41, true, 4)];
        yield return [new TextMessage("mañana, pingüino y cañón")];
        yield return [new MediaMessage("play_pause")];
        yield return [new AppMessage("open", "notepad")];
        yield return [new ClipboardMessage("texto", 2, true)];
        yield return [new PowerMessage("lock")];
        yield return [new PingMessage(42)];
        yield return [new PongMessage(42)];
        yield return [new RevokedMessage("revocado por el PC")];
        yield return [new ErrorMessage("bad_action", "Acción no permitida")];
    }

    [TestMethod]
    [DynamicData(nameof(Mensajes))]
    public void Cada_mensaje_sobrevive_al_round_trip(IProtocolMessage original)
    {
        var frame = MessageSerializer.ToFrame(original);
        var recuperado = MessageSerializer.FromFrame(frame);

        Assert.AreEqual(original.GetType(), recuperado.GetType());
        Assert.AreEqual(
            System.Text.Json.JsonSerializer.Serialize(original, MessageSerializer.Options),
            System.Text.Json.JsonSerializer.Serialize(recuperado, MessageSerializer.Options));
    }

    [TestMethod]
    public void El_texto_con_acentos_se_conserva_en_utf8()
    {
        const string texto = "Mañana: pingüino, cañón, ñandú y €";
        var frame = MessageSerializer.ToFrame(new TextMessage(texto));

        var recuperado = (TextMessage)MessageSerializer.FromFrame(frame);

        Assert.AreEqual(texto, recuperado.Utf8);
    }

    [TestMethod]
    public void Un_tipo_de_frame_sin_mensaje_conocido_falla()
    {
        var frame = new Frame(FrameType.Clipboard, System.Text.Encoding.UTF8.GetBytes("{}"));
        Assert.IsNotNull(MessageSerializer.FromFrame(frame));

        var desconocido = new Frame((FrameType)200, "{}"u8.ToArray());
        Assert.ThrowsExactly<ProtocolViolationException>(() => MessageSerializer.FromFrame(desconocido));
    }

    [TestMethod]
    public void Un_payload_que_no_es_json_falla_con_protocolo_invalido()
    {
        var frame = new Frame(FrameType.PointerMove, "no es json"u8.ToArray());
        Assert.ThrowsExactly<ProtocolViolationException>(() => MessageSerializer.FromFrame(frame));
    }

    [TestMethod]
    public void App_sin_id_se_serializa_sin_campo_id()
    {
        var frame = MessageSerializer.ToFrame(new AppMessage("switch"));
        var json = System.Text.Encoding.UTF8.GetString(frame.Payload);

        StringAssert.Contains(json, "\"action\":\"switch\"");
        Assert.IsFalse(json.Contains("\"id\"", StringComparison.Ordinal));
    }
}
