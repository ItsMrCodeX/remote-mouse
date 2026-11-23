using System.Runtime.InteropServices;

namespace LanPad.Receiver.Services;

public sealed class WindowsClipboard
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;
    private const uint GmemZeroInit = 0x0040;

    public async Task SetTextAsync(string text, CancellationToken cancellationToken = default)
    {
        await Task.Run(() => SetText(text), cancellationToken).ConfigureAwait(false);
    }

    public bool SetText(string text)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (TryOpenClipboard())
            {
                try
                {
                    EmptyClipboard();
                    var bytes = (text.Length + 1) * sizeof(char);
                    var memory = GlobalAlloc(GmemMoveable | GmemZeroInit, (UIntPtr)bytes);
                    if (memory == IntPtr.Zero)
                    {
                        return false;
                    }

                    var pointer = GlobalLock(memory);
                    if (pointer == IntPtr.Zero)
                    {
                        GlobalFree(memory);
                        return false;
                    }

                    try
                    {
                        var buffer = new char[text.Length + 1];
                        text.AsSpan().CopyTo(buffer);
                        Marshal.Copy(buffer, 0, pointer, buffer.Length);
                    }
                    finally
                    {
                        GlobalUnlock(memory);
                    }

                    if (SetClipboardData(CfUnicodeText, memory) == IntPtr.Zero)
                    {
                        GlobalFree(memory);
                        return false;
                    }

                    return true;
                }
                finally
                {
                    CloseClipboard();
                }
            }

            Thread.Sleep(20);
        }

        return false;
    }

    private static bool TryOpenClipboard()
    {
        for (var i = 0; i < 10; i++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                return true;
            }

            Thread.Sleep(15);
        }

        return false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr memory);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);
}

