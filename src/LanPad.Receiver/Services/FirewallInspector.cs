using System.Diagnostics;
using System.Text.Json;

namespace LanPad.Receiver.Services;

public sealed record FirewallProfileInfo(
    int InterfaceIndex,
    string InterfaceAlias,
    string Category,
    bool IsPublic)
{
    public string FixCommand => $"Set-NetConnectionProfile -InterfaceIndex {InterfaceIndex} -NetworkCategory Private";
}

/// <summary>
/// Lee los perfiles con Get-NetConnectionProfile. No cambia nada y no eleva.
/// </summary>
public sealed class FirewallInspector
{
    public async Task<(IReadOnlyList<FirewallProfileInfo> Profiles, string? Error)> InspectAsync(
        CancellationToken cancellationToken = default)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command \"Get-NetConnectionProfile | Select-Object InterfaceIndex,InterfaceAlias,NetworkCategory | ConvertTo-Json -Compress\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return ([], "No se pudo lanzar PowerShell para leer el firewall.");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                return ([], "PowerShell no respondió en 10 s al leer el perfil de firewall.");
            }

            var json = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(json))
            {
                return ([], string.IsNullOrWhiteSpace(error)
                    ? "Get-NetConnectionProfile no devolvió perfiles."
                    : error.Trim());
            }

            return (Parse(json), null);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or JsonException)
        {
            return ([], $"No se pudo leer el perfil de firewall: {ex.Message}");
        }
    }

    private static IReadOnlyList<FirewallProfileInfo> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var results = new List<FirewallProfileInfo>();
        var elements = document.RootElement.ValueKind == JsonValueKind.Array
            ? document.RootElement.EnumerateArray().ToArray()
            : [document.RootElement];

        foreach (var element in elements)
        {
            if (!TryGet(element, "InterfaceIndex", out var indexElement)
                || !TryGet(element, "InterfaceAlias", out var aliasElement)
                || !TryGet(element, "NetworkCategory", out var categoryElement))
            {
                continue;
            }

            var index = indexElement.ValueKind == JsonValueKind.Number
                ? indexElement.GetInt32()
                : int.TryParse(indexElement.ToString(), out var parsedIndex) ? parsedIndex : 0;
            var alias = aliasElement.ToString();
            var category = ReadCategory(categoryElement);
            if (index == 0 || string.IsNullOrWhiteSpace(alias))
            {
                continue;
            }

            results.Add(new FirewallProfileInfo(index, alias, category,
                category.Equals("Public", StringComparison.OrdinalIgnoreCase)));
        }

        return results;
    }

    private static string ReadCategory(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            return element.GetInt32() switch
            {
                0 => "Public",
                1 => "Private",
                2 => "DomainAuthenticated",
                _ => "Desconocido"
            };
        }

        var value = element.ToString();
        if (int.TryParse(value, out var number))
        {
            return number switch
            {
                0 => "Public",
                1 => "Private",
                2 => "DomainAuthenticated",
                _ => "Desconocido"
            };
        }

        return value;
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
