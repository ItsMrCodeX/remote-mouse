using System.Text.Json;
using LanPad.Protocol.Framing;

namespace LanPad.Protocol.Messages;

public sealed class ProtocolViolationException(string message, Exception? inner = null)
    : Exception(message, inner);

/// <summary>
/// Traduce entre mensajes y frames. El tipo de frame es la única fuente de verdad:
/// el JSON no repite un campo "t".
/// </summary>
public static class MessageSerializer
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static Frame ToFrame(IProtocolMessage message)
    {
        var type = TypeOf(message);
        var json = JsonSerializer.SerializeToUtf8Bytes(message, message.GetType(), Options);
        return new Frame(type, json);
    }

    public static IProtocolMessage FromFrame(Frame frame)
    {
        try
        {
            return frame.Type switch
            {
                FrameType.Hello => Deserialize<HelloMessage>(frame),
                FrameType.PairRequired => Deserialize<PairRequiredMessage>(frame),
                FrameType.PairRequest => Deserialize<PairRequestMessage>(frame),
                FrameType.PairOk => Deserialize<PairOkMessage>(frame),
                FrameType.AuthChallenge => Deserialize<AuthChallengeMessage>(frame),
                FrameType.Ready => Deserialize<ReadyMessage>(frame),
                FrameType.AuthOk => Deserialize<AuthOkMessage>(frame),
                FrameType.Reject => Deserialize<RejectMessage>(frame),
                FrameType.PointerMove => Deserialize<PointerMoveMessage>(frame),
                FrameType.PointerButton => Deserialize<PointerButtonMessage>(frame),
                FrameType.PointerScroll => Deserialize<PointerScrollMessage>(frame),
                FrameType.Key => Deserialize<KeyMessage>(frame),
                FrameType.Text => Deserialize<TextMessage>(frame),
                FrameType.Media => Deserialize<MediaMessage>(frame),
                FrameType.App => Deserialize<AppMessage>(frame),
                FrameType.Clipboard => Deserialize<ClipboardMessage>(frame),
                FrameType.Power => Deserialize<PowerMessage>(frame),
                FrameType.Ping => Deserialize<PingMessage>(frame),
                FrameType.Pong => Deserialize<PongMessage>(frame),
                FrameType.Revoked => Deserialize<RevokedMessage>(frame),
                FrameType.Error => Deserialize<ErrorMessage>(frame),
                _ => throw new ProtocolViolationException($"El tipo de frame {(byte)frame.Type} no es válido.")
            };
        }
        catch (JsonException ex)
        {
            throw new ProtocolViolationException($"El frame {frame.Type} no contiene un mensaje válido.", ex);
        }
    }

    private static T Deserialize<T>(Frame frame) where T : IProtocolMessage
        => JsonSerializer.Deserialize<T>(frame.Payload, Options)
           ?? throw new ProtocolViolationException($"El frame {frame.Type} llegó vacío.");

    private static FrameType TypeOf(IProtocolMessage message) => message switch
    {
        HelloMessage => FrameType.Hello,
        PairRequiredMessage => FrameType.PairRequired,
        PairRequestMessage => FrameType.PairRequest,
        PairOkMessage => FrameType.PairOk,
        AuthChallengeMessage => FrameType.AuthChallenge,
        ReadyMessage => FrameType.Ready,
        AuthOkMessage => FrameType.AuthOk,
        RejectMessage => FrameType.Reject,
        PointerMoveMessage => FrameType.PointerMove,
        PointerButtonMessage => FrameType.PointerButton,
        PointerScrollMessage => FrameType.PointerScroll,
        KeyMessage => FrameType.Key,
        TextMessage => FrameType.Text,
        MediaMessage => FrameType.Media,
        AppMessage => FrameType.App,
        ClipboardMessage => FrameType.Clipboard,
        PowerMessage => FrameType.Power,
        PingMessage => FrameType.Ping,
        PongMessage => FrameType.Pong,
        RevokedMessage => FrameType.Revoked,
        ErrorMessage => FrameType.Error,
        _ => throw new ProtocolViolationException($"El mensaje {message.GetType().Name} no tiene tipo de frame.")
    };
}
