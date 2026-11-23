namespace LanPad.Protocol.Messages;

public interface IProtocolMessage;

public sealed record HelloMessage(int ProtoVer, string DeviceId, string DeviceName, string ClientNonce)
    : IProtocolMessage;

public sealed record PairRequiredMessage(string ServerNonce, int ExpiresInSeconds) : IProtocolMessage;

public sealed record PairRequestMessage(string Nonce, string Cipher) : IProtocolMessage;

public sealed record PairOkMessage(string Nonce, string Cipher) : IProtocolMessage;

public sealed record AuthChallengeMessage(string ServerNonce) : IProtocolMessage;

public sealed record ReadyMessage(long ClientTicks) : IProtocolMessage;

public sealed record AuthOkMessage(long ServerTicks, string DeviceName, int Features, bool PublicFirewall = false)
    : IProtocolMessage;

public sealed record RejectMessage(string Code, int AttemptsLeft = 0, int RetryAfterSeconds = 0, string? Message = null)
    : IProtocolMessage;

public sealed record PointerMoveMessage(double X, double Y, bool Absolute) : IProtocolMessage;

public sealed record PointerButtonMessage(string Button, bool Down) : IProtocolMessage;

public sealed record PointerScrollMessage(double Dx, double Dy) : IProtocolMessage;

public sealed record KeyMessage(int Vk, bool Down, int Modifiers) : IProtocolMessage;

public sealed record TextMessage(string Utf8) : IProtocolMessage;

public sealed record MediaMessage(string Action) : IProtocolMessage;

public sealed record AppMessage(string Action, string? Id = null) : IProtocolMessage;

public sealed record ClipboardMessage(string Text, int Part, bool Last) : IProtocolMessage;

public sealed record PowerMessage(string Action) : IProtocolMessage;

public sealed record PingMessage(uint Seq) : IProtocolMessage;

public sealed record PongMessage(uint Seq) : IProtocolMessage;

public sealed record RevokedMessage(string Reason) : IProtocolMessage;

public sealed record ErrorMessage(string Code, string Message) : IProtocolMessage;
