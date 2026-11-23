using LanPad.Protocol.Diagnostics;

namespace LanPad.Controller.Services;

public sealed class SessionDiagnostics
{
    public event Action? Changed;

    public string? LastError { get; set; }

    public string? HostName { get; set; }

    public string? HostIp { get; set; }

    public int Port { get; set; } = 47820;

    public bool Connected { get; set; }

    public DateTimeOffset? ConnectedSince { get; set; }

    public LatencySnapshot Latency { get; set; } = new(null, 0, 0, 0, 0, 0);

    public string Transport { get; set; } = "sin red local";

    public string? InterfaceName { get; set; }

    public bool WifiWithoutInternet { get; set; }

    public bool PublicFirewall { get; set; }

    public int OffersFound { get; set; }

    public bool ManualTimeout { get; set; }

    public int ReconnectAttempts { get; set; }

    public IReadOnlyList<string> Addresses { get; set; } = [];

    public void Notify() => Changed?.Invoke();
}

