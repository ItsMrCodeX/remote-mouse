namespace LanPad.Protocol.Framing;

/// <summary>
/// Primer byte del payload de un frame. Los valores son parte del protocolo y no se cambian
/// sin subir la versión.
/// </summary>
public enum FrameType : byte
{
    Hello = 1,
    PairRequired = 2,
    PairRequest = 3,
    PairOk = 4,
    AuthChallenge = 5,
    Ready = 6,
    AuthOk = 7,
    Reject = 8,
    PointerMove = 10,
    PointerButton = 11,
    PointerScroll = 12,
    Key = 13,
    Text = 14,
    Media = 15,
    App = 16,
    Clipboard = 17,
    Power = 18,
    Ping = 19,
    Pong = 20,
    Revoked = 21,
    Error = 22
}
