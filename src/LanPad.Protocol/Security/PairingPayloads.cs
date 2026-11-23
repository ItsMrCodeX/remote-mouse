using System.Text.Json;
using LanPad.Protocol.Messages;

namespace LanPad.Protocol.Security;

public sealed record PairRequestPayload(string DeviceId, string DeviceName, long ClientTicks);

public sealed record PairOkPayload(string Secret, string Mac, string Fp);

public static class PairingPayloads
{
    public static byte[] Serialize(PairRequestPayload payload)
        => JsonSerializer.SerializeToUtf8Bytes(payload, MessageSerializer.Options);

    public static byte[] Serialize(PairOkPayload payload)
        => JsonSerializer.SerializeToUtf8Bytes(payload, MessageSerializer.Options);

    public static PairRequestPayload ParseRequest(byte[] payload)
        => JsonSerializer.Deserialize<PairRequestPayload>(payload, MessageSerializer.Options)
           ?? throw new SecureChannelException("La petición de emparejamiento llegó vacía.");

    public static PairOkPayload ParseOk(byte[] payload)
        => JsonSerializer.Deserialize<PairOkPayload>(payload, MessageSerializer.Options)
           ?? throw new SecureChannelException("La respuesta de emparejamiento llegó vacía.");
}
