using System.Security.Cryptography;
using System.Text;

namespace LanPad.Protocol.Security;

public sealed record PairingBox(byte[] Nonce, byte[] Ciphertext);

public static class PairingCrypto
{
    public const int Pbkdf2Iterations = 210_000;
    private static readonly byte[] AadPrefix = "LanPad pair v1"u8.ToArray();

    public static byte[] DeriveKey(string pin, byte[] clientNonce, byte[] serverNonce)
    {
        var saltInput = new byte[clientNonce.Length + serverNonce.Length + AadPrefix.Length];
        AadPrefix.CopyTo(saltInput, 0);
        clientNonce.CopyTo(saltInput, AadPrefix.Length);
        serverNonce.CopyTo(saltInput, AadPrefix.Length + clientNonce.Length);
        var salt = SHA256.HashData(saltInput);
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(pin),
            salt,
            Pbkdf2Iterations,
            HashAlgorithmName.SHA256,
            32);
    }

    public static byte[] BuildAad(byte[] clientNonce, byte[] serverNonce)
    {
        var aad = new byte[AadPrefix.Length + clientNonce.Length + serverNonce.Length];
        AadPrefix.CopyTo(aad, 0);
        clientNonce.CopyTo(aad, AadPrefix.Length);
        serverNonce.CopyTo(aad, AadPrefix.Length + clientNonce.Length);
        return aad;
    }

    public static PairingBox Seal(byte[] key, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> aad)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];

        using (var aes = new AesGcm(key, 16))
        {
            aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
        }

        var combined = new byte[ciphertext.Length + tag.Length];
        ciphertext.CopyTo(combined, 0);
        tag.CopyTo(combined, ciphertext.Length);
        return new PairingBox(nonce, combined);
    }

    public static byte[] Open(byte[] key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertextAndTag, ReadOnlySpan<byte> aad)
    {
        if (nonce.Length != 12 || ciphertextAndTag.Length < 16)
        {
            throw new CryptographicException("Caja de emparejamiento con formato inválido.");
        }

        var ciphertext = ciphertextAndTag[..^16];
        var tag = ciphertextAndTag[^16..];
        var plaintext = new byte[ciphertext.Length];

        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, aad);
        return plaintext;
    }
}

