using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LanPad.Protocol.Framing;
using LanPad.Protocol.Messages;

namespace LanPad.Protocol.Security;

public class SecureChannelException(string message, Exception? inner = null)
    : Exception(message, inner);

public sealed class ReplayDetectedException(ulong counter, ulong lastAccepted)
    : SecureChannelException($"El contador {counter} no es mayor que el último aceptado ({lastAccepted}).");

/// <summary>
/// Cabecera clara que también se usa como AAD:
/// [versión][dirección][contador 8][seq 4] = 14 bytes.
/// </summary>
public sealed record SecureFrame(Frame Frame, ulong Counter, uint Seq)
{
    public byte[] Payload => Frame.Payload;
}

public sealed record OpenedFrame(ulong Counter, uint Seq, byte[] Payload);

/// <summary>
/// Cifra cada frame con AES-GCM y una clave HKDF(secreto, nonce de sesión, contador).
/// El receptor exige un contador estrictamente creciente.
/// </summary>
public sealed class SecureFrameCodec
{
    public const int Overhead = 1 + 1 + 8 + 4 + 12 + 16;
    private const byte Version = 1;
    private const byte ClientToServer = 1;
    private const byte ServerToClient = 2;
    private static readonly byte[] Salt = "LanPad session v1"u8.ToArray();

    private readonly byte[] _secret;
    private readonly byte[] _sessionNonce;
    private readonly byte _sendDirection;
    private readonly byte _receiveDirection;
    private readonly object _gate = new();

    private ulong _sendCounter;
    private uint _sendSeq;
    private ulong? _lastAcceptedCounter;

    public SecureFrameCodec(byte[] secret, byte[] sessionNonce, bool isClient)
    {
        if (secret.Length != 32)
        {
            throw new ArgumentException("El secreto debe tener 32 bytes.", nameof(secret));
        }

        if (sessionNonce.Length != 16)
        {
            throw new ArgumentException("El nonce de sesión debe tener 16 bytes.", nameof(sessionNonce));
        }

        _secret = secret.ToArray();
        _sessionNonce = sessionNonce.ToArray();
        _sendDirection = isClient ? ClientToServer : ServerToClient;
        _receiveDirection = isClient ? ServerToClient : ClientToServer;
    }

    public SecureFrame Seal(byte[] plaintext)
    {
        if (plaintext.Length > FrameCodec.MaxPayloadLength - Overhead)
        {
            throw new FrameTooLargeException((uint)(plaintext.Length + Overhead));
        }

        lock (_gate)
        {
            var counter = _sendCounter++;
            var seq = _sendSeq++;
            var header = BuildHeader(_sendDirection, counter, seq);
            var key = DeriveKey(_secret, _sessionNonce, _sendDirection, counter);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var ciphertext = new byte[plaintext.Length];
            var tag = new byte[16];

            using (var aes = new AesGcm(key, 16))
            {
                aes.Encrypt(nonce, plaintext, ciphertext, tag, header);
            }

            var payload = new byte[header.Length + nonce.Length + ciphertext.Length + tag.Length];
            header.CopyTo(payload, 0);
            nonce.CopyTo(payload, header.Length);
            ciphertext.CopyTo(payload, header.Length + nonce.Length);
            tag.CopyTo(payload, header.Length + nonce.Length + ciphertext.Length);

            return new SecureFrame(new Frame(FrameType.Ping, payload), counter, seq);
        }
    }

    public SecureFrame SealMessage(IProtocolMessage message)
    {
        var serialized = MessageSerializer.ToFrame(message);
        var sealedFrame = Seal(serialized.Payload);
        return sealedFrame with { Frame = new Frame(serialized.Type, sealedFrame.Payload) };
    }

    public OpenedFrame Open(Frame frame)
    {
        var payload = frame.Payload;
        if (payload.Length < Overhead)
        {
            throw new SecureChannelException("El frame cifrado es más corto que su cabecera.");
        }

        if (payload[0] != Version)
        {
            throw new SecureChannelException($"Versión de cifrado {payload[0]} no soportada.");
        }

        if (payload[1] != _receiveDirection)
        {
            throw new SecureChannelException("La dirección del frame no corresponde a este extremo.");
        }

        var counter = BinaryPrimitives.ReadUInt64BigEndian(payload.AsSpan(2, 8));
        var seq = BinaryPrimitives.ReadUInt32BigEndian(payload.AsSpan(10, 4));

        lock (_gate)
        {
            if (_lastAcceptedCounter is { } lastAccepted && counter <= lastAccepted)
            {
                throw new ReplayDetectedException(counter, lastAccepted);
            }
        }

        var header = payload.AsSpan(0, 14);
        var nonce = payload.AsSpan(14, 12);
        var ciphertext = payload.AsSpan(26, payload.Length - 26 - 16);
        var tag = payload.AsSpan(payload.Length - 16, 16);
        var key = DeriveKey(_secret, _sessionNonce, _receiveDirection, counter);
        var plaintext = new byte[ciphertext.Length];

        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, ciphertext, tag, plaintext, header);
        }
        catch (CryptographicException ex)
        {
            throw new SecureChannelException("El frame no se pudo autenticar.", ex);
        }

        lock (_gate)
        {
            if (_lastAcceptedCounter is { } lastAccepted && counter <= lastAccepted)
            {
                throw new ReplayDetectedException(counter, lastAccepted);
            }

            _lastAcceptedCounter = counter;
        }

        return new OpenedFrame(counter, seq, plaintext);
    }

    public IProtocolMessage OpenMessage(Frame frame)
    {
        var opened = Open(frame);
        return MessageSerializer.FromFrame(new Frame(frame.Type, opened.Payload));
    }

    private static byte[] BuildHeader(byte direction, ulong counter, uint seq)
    {
        var header = new byte[14];
        header[0] = Version;
        header[1] = direction;
        BinaryPrimitives.WriteUInt64BigEndian(header.AsSpan(2, 8), counter);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(10, 4), seq);
        return header;
    }

    private static byte[] DeriveKey(byte[] secret, byte[] sessionNonce, byte direction, ulong counter)
    {
        var info = new byte[1 + sessionNonce.Length + 8];
        info[0] = direction;
        sessionNonce.CopyTo(info, 1);
        BinaryPrimitives.WriteUInt64BigEndian(info.AsSpan(1 + sessionNonce.Length, 8), counter);
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, Salt, info);
    }
}

