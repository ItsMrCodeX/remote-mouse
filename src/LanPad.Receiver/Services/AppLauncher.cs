using System.Diagnostics;

namespace LanPad.Receiver.Services;

/// <summary>
/// Solo abre identificadores conocidos. Un mensaje de red no elige rutas ni ejecutables.
/// </summary>
public sealed class AppLauncher
{
    private static readonly Dictionary<string, string> Apps = new(StringComparer.OrdinalIgnoreCase)
    {
        ["browser"] = "https://www.bing.com",
        ["explorer"] = "explorer.exe",
        ["notepad"] = "notepad.exe",
        ["calc"] = "calc.exe",
        ["settings"] = "ms-settings:"
    };

    public void Execute(string action, string? id)
    {
        if (action.Equals("switch", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("Alt+Tab lo inyecta el sink, no el lanzador.");
        }

        if (!action.Equals("open", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Acción de app no permitida: {action}.");
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidOperationException("Falta el identificador de la app.");
        }

        if (id.Equals("terminal", StringComparison.OrdinalIgnoreCase))
        {
            Start("wt.exe", string.Empty);
            return;
        }

        if (!Apps.TryGetValue(id, out var target))
        {
            throw new InvalidOperationException($"App no permitida: {id}.");
        }

        Start(target, string.Empty);
    }

    private static void Start(string file, string arguments)
        => Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true });
}
