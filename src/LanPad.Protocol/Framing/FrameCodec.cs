using System.Buffers;
using System.Buffers.Binary;

namespace LanPad.Protocol.Framing;

public sealed class FrameTooLargeException(uint declaredLength)
    : IOException($"El frame declara {declaredLength} bytes y el máximo es {FrameCodec.MaxPayloadLength}.")
{
    public uint DeclaredLength { get; } = declaredLength;
}

/// <summary>
/// Lee y escribe el framing [uint32 longitud BE][byte tipo][payload].
/// La longitud cuenta solo el payload.
/// </summary>
public static class FrameCodec
{
    public const int MaxPayloadLength = 65536;
    public const int HeaderLength = 5;

    public static async ValueTask WriteAsync(
        Stream stream,
        FrameType type,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken = default)
    {
        if (payload.Length > MaxPayloadLength)
        {
            throw new FrameTooLargeException((uint)payload.Length);
        }

        var header = new byte[HeaderLength];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)payload.Length);
        header[4] = (byte)type;

        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        if (!payload.IsEmpty)
        {
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        }

        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Devuelve null cuando el otro extremo cerró justo antes de empezar un frame.
    /// Cualquier corte a mitad de cabecera o de payload lanza EndOfStreamException.
    /// </summary>
    public static async ValueTask<Frame?> ReadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        var header = new byte[HeaderLength];

        var first = await stream.ReadAsync(header.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
        if (first == 0)
        {
            return null;
        }

        await stream.ReadExactlyAsync(header.AsMemory(1), cancellationToken).ConfigureAwait(false);

        var length = BinaryPrimitives.ReadUInt32BigEndian(header);
        if (length > MaxPayloadLength)
        {
            throw new FrameTooLargeException(length);
        }

        var type = (FrameType)header[4];
        if (length == 0)
        {
            return new Frame(type, []);
        }

        var payload = ArrayPool<byte>.Shared.Rent((int)length);
        try
        {
            await stream.ReadExactlyAsync(payload.AsMemory(0, (int)length), cancellationToken).ConfigureAwait(false);
            return new Frame(type, payload.AsSpan(0, (int)length).ToArray());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(payload);
        }
    }
}
