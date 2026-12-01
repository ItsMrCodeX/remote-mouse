using System.Diagnostics;
using LanPad.Protocol.Server;

namespace LanPad.Receiver.Services;

/// <summary>
/// Inyección nativa con SendInput. Acumula restos subpíxel en relativo y usa el
/// escritorio virtual completo en absoluto.
/// </summary>
public sealed class WindowsInputSink : IInputSink
{
    private static readonly HashSet<ushort> ExtendedKeys =
    [
        0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28,
        0x2D, 0x2E, 0x90, 0xA3, 0xA5,
        0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3
    ];

    private static readonly IReadOnlyDictionary<string, ushort> MediaKeys = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
    {
        ["play_pause"] = 0xB3,
        ["next"] = 0xB0,
        ["previous"] = 0xB1,
        ["stop"] = 0xB2,
        ["volume_up"] = 0xAF,
        ["volume_down"] = 0xAE,
        ["mute"] = 0xAD
    };

    private readonly object _gate = new();
    private readonly HashSet<ushort> _pressedKeys = [];
    private readonly HashSet<ushort> _chordModifiers = [];
    private readonly HashSet<string> _pressedButtons = new(StringComparer.Ordinal);
    private readonly AppLauncher _apps;
    private readonly PowerActions _power;
    private readonly WindowsClipboard _clipboard;

    private double _sensitivity = 1.0;
    private bool _naturalScroll = true;
    private string _keyboardMode = "unicode";
    private double _residualX;
    private double _residualY;

    public WindowsInputSink(AppLauncher apps, PowerActions power, WindowsClipboard clipboard)
    {
        _apps = apps;
        _power = power;
        _clipboard = clipboard;
    }

    public void ApplySettings(double sensitivity, bool naturalScroll, string keyboardMode)
    {
        lock (_gate)
        {
            _sensitivity = Math.Clamp(sensitivity, 0.2, 4.0);
            _naturalScroll = naturalScroll;
            _keyboardMode = keyboardMode;
        }
    }

    public void MoveRelative(double dx, double dy)
    {
        lock (_gate)
        {
            _residualX += dx * _sensitivity;
            _residualY += dy * _sensitivity;
            var moveX = (int)Math.Truncate(_residualX);
            var moveY = (int)Math.Truncate(_residualY);
            if (moveX == 0 && moveY == 0)
            {
                return;
            }

            _residualX -= moveX;
            _residualY -= moveY;
            var started = Stopwatch.GetTimestamp();
            NativeInput.Send(NativeInput.Mouse(NativeInput.MouseMove, moveX, moveY));
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            if (elapsed > 3)
            {
                ReceiverHost.Trace($"input move {elapsed:0.0} ms ({moveX},{moveY})");
            }
        }
    }

    public void MoveAbsolute(double x, double y)
    {
        lock (_gate)
        {
            var nx = (int)Math.Round(Math.Clamp(x, 0, 1) * 65535);
            var ny = (int)Math.Round(Math.Clamp(y, 0, 1) * 65535);
            NativeInput.Send(NativeInput.Mouse(
                NativeInput.MouseMove | NativeInput.MouseAbsolute | NativeInput.MouseVirtualDesk, nx, ny));
        }
    }

    public void Button(string button, bool down)
    {
        var flag = (button, down) switch
        {
            ("left", true) => NativeInput.MouseLeftDown,
            ("left", false) => NativeInput.MouseLeftUp,
            ("right", true) => NativeInput.MouseRightDown,
            ("right", false) => NativeInput.MouseRightUp,
            ("middle", true) => NativeInput.MouseMiddleDown,
            ("middle", false) => NativeInput.MouseMiddleUp,
            _ => 0u
        };

        if (flag == 0)
        {
            throw new InvalidOperationException($"Botón no permitido: {button}.");
        }

        lock (_gate)
        {
            NativeInput.Send(NativeInput.Mouse(flag));
            if (down)
            {
                _pressedButtons.Add(button);
            }
            else
            {
                _pressedButtons.Remove(button);
            }
        }
    }

    public void Scroll(double dx, double dy)
    {
        lock (_gate)
        {
            if (Math.Abs(dy) > 0.001)
            {
                var notches = (int)Math.Round(dy * 120);
                if (_naturalScroll)
                {
                    notches = -notches;
                }

                if (notches != 0)
                {
                    NativeInput.Send(NativeInput.Mouse(NativeInput.MouseWheel, data: notches));
                }
            }

            if (Math.Abs(dx) > 0.001)
            {
                var notches = (int)Math.Round(dx * 120);
                if (notches != 0)
                {
                    NativeInput.Send(NativeInput.Mouse(NativeInput.MouseHWheel, data: notches));
                }
            }
        }
    }

    public void Key(int vk, bool down, int modifiers)
    {
        if (vk is < 1 or > 255)
        {
            throw new InvalidOperationException($"Código de tecla no válido: {vk}.");
        }

        lock (_gate)
        {
            if (down)
            {
                foreach (var modifier in ModifierKeys(modifiers))
                {
                    if (modifier != vk && _chordModifiers.Add(modifier))
                    {
                        SendKey(modifier, isDown: true);
                    }
                }

                SendKey((ushort)vk, isDown: true);
                _pressedKeys.Add((ushort)vk);
            }
            else
            {
                SendKey((ushort)vk, isDown: false);
                _pressedKeys.Remove((ushort)vk);
                foreach (var modifier in _chordModifiers.ToArray())
                {
                    SendKey(modifier, isDown: false);
                    _chordModifiers.Remove(modifier);
                }
            }
        }
    }

    public void Text(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_gate)
        {
            if (_keyboardMode.Equals("compatible", StringComparison.OrdinalIgnoreCase))
            {
                SendCompatibleText(text);
            }
            else
            {
                SendUnicodeText(text);
            }
        }
    }

    public void Media(string action)
    {
        if (!MediaKeys.TryGetValue(action, out var vk))
        {
            throw new InvalidOperationException($"Acción multimedia no permitida: {action}.");
        }

        lock (_gate)
        {
            SendKey(vk, isDown: true);
            SendKey(vk, isDown: false);
        }
    }

    public void App(string action, string? id)
    {
        if (action.Equals("switch", StringComparison.OrdinalIgnoreCase))
        {
            lock (_gate)
            {
                SendKey(NativeInput.VkMenu, isDown: true);
                SendKey(NativeInput.VkTab, isDown: true);
                SendKey(NativeInput.VkTab, isDown: false);
                SendKey(NativeInput.VkMenu, isDown: false);
            }

            return;
        }

        _apps.Execute(action, id);
    }

    public void ClipboardText(string text)
    {
        if (!_clipboard.SetText(text))
        {
            throw new InvalidOperationException("El portapapeles de Windows está ocupado o rechazó el texto.");
        }
    }

    public void Power(string action) => _power.Execute(action);

    public void ReleaseAll()
    {
        lock (_gate)
        {
            foreach (var vk in _pressedKeys.ToArray())
            {
                SendKey(vk, isDown: false);
            }

            foreach (var modifier in _chordModifiers.ToArray())
            {
                SendKey(modifier, isDown: false);
            }

            foreach (var button in _pressedButtons.ToArray())
            {
                var up = button switch
                {
                    "left" => NativeInput.MouseLeftUp,
                    "right" => NativeInput.MouseRightUp,
                    "middle" => NativeInput.MouseMiddleUp,
                    _ => 0u
                };
                if (up != 0)
                {
                    NativeInput.Send(NativeInput.Mouse(up));
                }
            }

            _pressedKeys.Clear();
            _chordModifiers.Clear();
            _pressedButtons.Clear();
        }
    }

    private void SendKey(ushort vk, bool isDown)
    {
        var flags = isDown ? 0u : NativeInput.KeyUp;
        if (ExtendedKeys.Contains(vk))
        {
            flags |= NativeInput.KeyExtended;
        }

        NativeInput.Send(NativeInput.Keyboard(vk, 0, flags));
    }

    private static IEnumerable<ushort> ModifierKeys(int modifiers)
    {
        if ((modifiers & 1) != 0)
        {
            yield return NativeInput.VkControl;
        }

        if ((modifiers & 2) != 0)
        {
            yield return NativeInput.VkMenu;
        }

        if ((modifiers & 4) != 0)
        {
            yield return NativeInput.VkShift;
        }

        if ((modifiers & 8) != 0)
        {
            yield return NativeInput.VkLWin;
        }
    }

    private static void SendUnicodeText(string text)
    {
        foreach (var ch in text)
        {
            NativeInput.Send(
                NativeInput.Keyboard(0, ch, NativeInput.KeyUnicode),
                NativeInput.Keyboard(0, ch, NativeInput.KeyUnicode | NativeInput.KeyUp));
        }
    }

    private void SendCompatibleText(string text)
    {
        var layout = NativeInput.GetKeyboardLayout(
            NativeInput.GetWindowThreadProcessId(NativeInput.GetForegroundWindow(), IntPtr.Zero));

        foreach (var ch in text)
        {
            if (char.IsSurrogate(ch) || ch == '\n' || ch == '\r')
            {
                SendUnicodeText(ch.ToString());
                continue;
            }

            var scan = NativeInput.VkKeyScanEx(ch, layout);
            if (scan == -1)
            {
                SendUnicodeText(ch.ToString());
                continue;
            }

            var vk = (ushort)(scan & 0xFF);
            var state = (scan >> 8) & 0xFF;
            if ((state & 1) != 0)
            {
                SendKey(NativeInput.VkShift, true);
            }

            if ((state & 2) != 0)
            {
                SendKey(NativeInput.VkControl, true);
            }

            if ((state & 4) != 0)
            {
                SendKey(NativeInput.VkMenu, true);
            }

            SendKey(vk, true);
            SendKey(vk, false);
            if ((state & 4) != 0)
            {
                SendKey(NativeInput.VkMenu, false);
            }

            if ((state & 2) != 0)
            {
                SendKey(NativeInput.VkControl, false);
            }

            if ((state & 1) != 0)
            {
                SendKey(NativeInput.VkShift, false);
            }
        }
    }
}
