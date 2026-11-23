using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LanPad.Receiver.Services;

public sealed class PowerActions
{
    public void Execute(string action)
    {
        switch (action)
        {
            case "lock":
                if (!LockWorkStation())
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows no pudo bloquear la sesión.");
                }

                break;
            case "sleep":
                if (!SetSuspendState(false, false, false))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows no pudo suspender el equipo.");
                }

                break;
            case "screen_off":
                SendMessage(new IntPtr(0xFFFF), 0x0112, new IntPtr(0xF170), new IntPtr(2));
                break;
            case "shutdown":
                if (!ExitWindowsEx(0x00000008 | 0x00000400, 0))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows no permitió apagar el equipo.");
                }

                break;
            case "restart":
                if (!ExitWindowsEx(0x00000002 | 0x00000400, 0))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows no permitió reiniciar el equipo.");
                }

                break;
            default:
                throw new InvalidOperationException($"Acción de energía no permitida: {action}.");
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ExitWindowsEx(uint flags, uint reason);
}
