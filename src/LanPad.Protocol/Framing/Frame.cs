namespace LanPad.Protocol.Framing;

public sealed record Frame(FrameType Type, byte[] Payload)
{
    public static Frame From(FrameType type, ReadOnlyMemory<byte> payload)
        => new(type, payload.ToArray());
}
