using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LanPad.Receiver.Services;

public interface ISecretProtector
{
    string Protect(byte[] plaintext);

    byte[] Unprotect(string protectedValue);
}

/// <summary>
/// DPAPI de usuario con CryptProtectData. Sin UI y sin elevar.
/// Se usa P/Invoke para no añadir el paquete de compatibilidad.
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private const uint CryptProtectUiForbidden = 0x1;

    public string Protect(byte[] plaintext)
    {
        var output = Transform(plaintext, protect: true);
        return Convert.ToBase64String(output);
    }

    public byte[] Unprotect(string protectedValue)
    {
        var input = Convert.FromBase64String(protectedValue);
        return Transform(input, protect: false);
    }

    private static byte[] Transform(byte[] input, bool protect)
    {
        var inputHandle = GCHandle.Alloc(input, GCHandleType.Pinned);
        var inputBlob = new DataBlob
        {
            Size = input.Length,
            Data = Marshal.UnsafeAddrOfPinnedArrayElement(input, 0)
        };

        DataBlob outputBlob;
        try
        {
            var ok = protect
                ? CryptProtectData(ref inputBlob, "LanPad", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outputBlob)
                : CryptUnprotectData(ref inputBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outputBlob);

            if (!ok)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "DPAPI no pudo transformar el secreto.");
            }
        }
        finally
        {
            inputHandle.Free();
        }

        try
        {
            var result = new byte[outputBlob.Size];
            Marshal.Copy(outputBlob.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            LocalFree(outputBlob.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
