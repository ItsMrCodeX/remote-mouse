using System.Net;
using LanPad.Controller.Services;

namespace LanPad.Controller.Models;

public sealed record ConnectionTarget(
    string Name,
    string Host,
    IPAddress Address,
    int Port,
    string? Fingerprint,
    string? Mac,
    KnownDevice? Known)
{
    public string Key => !string.IsNullOrWhiteSpace(Fingerprint) ? Fingerprint! : $"{Address}:{Port}";

    public string DisplayAddress => $"{Address}:{Port}";
}
