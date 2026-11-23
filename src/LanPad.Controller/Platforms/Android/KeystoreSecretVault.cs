using System.Text;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace LanPad.Controller.Platforms;

public interface ISecretVault
{
    string Protect(string plaintext);

    string Unprotect(string protectedValue);
}

/// <summary>
/// Clave AES del Android Keystore. El material no sale del Keystore; la app solo
/// guarda IV + ciphertext.
/// </summary>
public sealed class KeystoreSecretVault : ISecretVault
{
    private const string Alias = "lanpad.secrets.v1";
    private const string Provider = "AndroidKeyStore";
    private readonly object _gate = new();

    public string Protect(string plaintext)
    {
        lock (_gate)
        {
            var key = GetOrCreateKey();
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(CipherMode.EncryptMode, key);
            var ciphertext = cipher.DoFinal(Encoding.UTF8.GetBytes(plaintext))
                             ?? throw new InvalidOperationException("El cifrado devolvió vacío.");
            var iv = cipher.GetIV() ?? throw new InvalidOperationException("El cifrado no devolvió IV.");
            return $"{Convert.ToBase64String(iv)}:{Convert.ToBase64String(ciphertext)}";
        }
    }

    public string Unprotect(string protectedValue)
    {
        lock (_gate)
        {
            var parts = protectedValue.Split(':');
            if (parts.Length != 2)
            {
                throw new InvalidOperationException("Secreto almacenado con formato inválido.");
            }

            var key = GetOrCreateKey();
            var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
            cipher.Init(
                CipherMode.DecryptMode,
                key,
                new GCMParameterSpec(128, Convert.FromBase64String(parts[0])));
            var plaintext = cipher.DoFinal(Convert.FromBase64String(parts[1]))
                            ?? throw new InvalidOperationException("El descifrado devolvió vacío.");
            return Encoding.UTF8.GetString(plaintext);
        }
    }

    private static IKey GetOrCreateKey()
    {
        var keyStore = KeyStore.GetInstance(Provider)!;
        keyStore.Load(null);
        if (keyStore.ContainsAlias(Alias))
        {
            return keyStore.GetKey(Alias, null)!;
        }

        var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        var spec = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .Build();
        generator.Init(spec);
        return generator.GenerateKey()!;
    }
}


