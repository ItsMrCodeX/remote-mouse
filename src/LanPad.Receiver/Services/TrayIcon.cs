using System.ComponentModel;
using System.Runtime.InteropServices;

namespace LanPad.Receiver.Services;

/// <summary>
/// Bandeja con Shell_NotifyIcon sobre una ventana message-only. Sin dependencias extra.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint WmApp = 0x8000;
    private const uint WmTray = WmApp + 1;
    private const uint WmNull = 0x0000;
    private const uint WmCommand = 0x0111;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;

    private const uint NifMessage = 0x1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifInfo = 0x10;
    private const uint NimAdd = 0x0;
    private const uint NimModify = 0x1;
    private const uint NimDelete = 0x2;
    private const uint NiifInfo = 0x1;

    private const uint MfString = 0x0;
    private const uint MfSeparator = 0x800;
    private const uint TpmReturnCmd = 0x100;
    private const uint TpmRightButton = 0x2;
    private const uint TpmNoNotify = 0x80;

    private readonly WndProcDelegate _wndProc;
    private readonly string _className = $"LanPadTray_{Guid.NewGuid():N}";
    private readonly uint _taskbarCreatedMessage;
    private readonly string _tooltip;
    private readonly Action _showSettings;
    private readonly Action _copyAddress;
    private readonly Action _restart;
    private readonly Action _exit;

    private IntPtr _window;
    private IntPtr _icon;
    private bool _added;

    public TrayIcon(
        string tooltip,
        Action showSettings,
        Action copyAddress,
        Action restart,
        Action exit)
    {
        _tooltip = tooltip;
        _showSettings = showSettings;
        _copyAddress = copyAddress;
        _restart = restart;
        _exit = exit;
        _wndProc = WndProc;
        _taskbarCreatedMessage = RegisterWindowMessage("TaskbarCreated");
        CreateWindow();
        AddIcon();
    }

    public string? LastError { get; private set; }

    public void UpdateTooltip(string tooltip)
    {
        if (!_added)
        {
            return;
        }

        var data = CreateData(tooltip);
        data.Flags = NifTip;
        if (!ShellNotifyIcon(NimModify, ref data))
        {
            LastError = new Win32Exception(Marshal.GetLastWin32Error()).Message;
        }
    }

    public void ShowBalloon(string title, string message)
    {
        if (!_added)
        {
            return;
        }

        var data = CreateData(_tooltip);
        data.Flags = NifInfo;
        data.InfoTitle = Truncate(title, 63);
        data.Info = Truncate(message, 255);
        data.InfoFlags = NiifInfo;
        data.InfoTimeout = 5000;
        ShellNotifyIcon(NimModify, ref data);
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = CreateData(_tooltip);
            ShellNotifyIcon(NimDelete, ref data);
            _added = false;
        }

        if (_icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }

        if (_window != IntPtr.Zero)
        {
            DestroyWindow(_window);
            _window = IntPtr.Zero;
            UnregisterClass(_className, GetModuleHandle(null));
        }
    }

    private void CreateWindow()
    {
        var module = GetModuleHandle(null);
        var wndClass = new WndClass
        {
            Size = (uint)Marshal.SizeOf<WndClass>(),
            WndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            Instance = module,
            ClassName = _className
        };

        if (RegisterClassEx(ref wndClass) == 0)
        {
            var error = Marshal.GetLastWin32Error();
            if (error != 1410)
            {
                LastError = new Win32Exception(error, "No se pudo registrar la ventana de bandeja.").Message;
                return;
            }
        }

        _window = CreateWindowEx(
            0, _className, "LanPad", 0, 0, 0, 0, 0,
            new IntPtr(-3), IntPtr.Zero, module, IntPtr.Zero);
        if (_window == IntPtr.Zero)
        {
            LastError = new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo crear la ventana de bandeja.").Message;
        }
    }

    private void AddIcon()
    {
        if (_window == IntPtr.Zero)
        {
            return;
        }

        _icon = LoadAppIcon();
        var data = CreateData(_tooltip);
        data.Flags = NifMessage | NifIcon | NifTip;
        data.CallbackMessage = WmTray;
        data.Icon = _icon;
        _added = ShellNotifyIcon(NimAdd, ref data);
        if (!_added)
        {
            LastError = new Win32Exception(Marshal.GetLastWin32Error(), "Windows rechazó el icono de bandeja.").Message;
        }
    }

    private static IntPtr LoadAppIcon()
    {
        var exe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exe))
        {
            var extracted = ExtractIcon(IntPtr.Zero, exe, 0);
            if (extracted != IntPtr.Zero)
            {
                return extracted;
            }
        }

        return LoadIcon(IntPtr.Zero, new IntPtr(32512));
    }

    private NotifyIconData CreateData(string tooltip) => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = _window,
        Id = 1,
        Tooltip = Truncate(tooltip, 127)
    };

    private IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == _taskbarCreatedMessage && _taskbarCreatedMessage != 0)
        {
            _added = false;
            AddIcon();
            return IntPtr.Zero;
        }

        if (message == WmTray)
        {
            var notification = (uint)(lParam.ToInt64() & 0xFFFF);
            if (notification == WmLButtonDblClk)
            {
                _showSettings();
            }
            else if (notification is WmRButtonUp or WmContextMenu)
            {
                ShowMenu();
            }

            return IntPtr.Zero;
        }

        if (message == WmCommand)
        {
            ExecuteCommand((uint)(wParam.ToInt64() & 0xFFFF));
            return IntPtr.Zero;
        }

        return DefWindowProc(hWnd, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            AppendMenu(menu, MfString, 1, "Abrir ajustes");
            AppendMenu(menu, MfString, 2, "Copiar dirección");
            AppendMenu(menu, MfString, 3, "Reiniciar conexiones");
            AppendMenu(menu, MfSeparator, 0, null);
            AppendMenu(menu, MfString, 4, "Salir");

            GetCursorPos(out var cursor);
            SetForegroundWindow(_window);
            var command = TrackPopupMenu(
                menu,
                TpmReturnCmd | TpmRightButton | TpmNoNotify,
                cursor.X,
                cursor.Y,
                0,
                _window,
                IntPtr.Zero);
            PostMessage(_window, WmNull, IntPtr.Zero, IntPtr.Zero);
            if (command != 0)
            {
                ExecuteCommand((uint)command);
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    private void ExecuteCommand(uint id)
    {
        switch (id)
        {
            case 1:
                _showSettings();
                break;
            case 2:
                _copyAddress();
                break;
            case 3:
                _restart();
                break;
            case 4:
                _exit();
                break;
        }
    }

    private static string Truncate(string value, int max)
        => value.Length <= max ? value : value[..max];

    private static bool ShellNotifyIcon(uint message, ref NotifyIconData data)
        => Shell_NotifyIcon(message, ref data);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public IntPtr Icon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tooltip;

        public uint State;
        public uint StateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;

        public uint InfoTimeout;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;

        public uint InfoFlags;
        public Guid ItemGuid;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint Size;
        public uint Style;
        public IntPtr WndProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string ClassName;

        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClass windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint extendedStyle,
        string className,
        string windowName,
        uint style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string className, IntPtr instance);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr ExtractIcon(IntPtr instance, string exeFileName, int iconIndex);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, uint id, string? text);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenu(
        IntPtr menu, uint flags, int x, int y, int reserved, IntPtr window, IntPtr rectangle);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
