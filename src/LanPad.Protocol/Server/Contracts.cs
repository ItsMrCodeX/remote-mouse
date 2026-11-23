using LanPad.Protocol.Diagnostics;
using LanPad.Protocol.Security;

namespace LanPad.Protocol.Server;

public sealed record PairedDevice(
    string DeviceId,
    string DeviceName,
    byte[] Secret,
    DateTimeOffset PairedAt,
    DateTimeOffset LastSeen,
    string? LastIp)
{
    public bool HasValidSecret => Secret.Length == 32;
}

/// <summary>
/// Persistencia de dispositivos emparejados. El almacén real cifra el secreto con DPAPI.
/// El servidor solo ve el secreto en claro el tiempo necesario para derivar claves.
/// </summary>
public interface IPairedDeviceStore
{
    Task<PairedDevice?> FindAsync(string deviceId, CancellationToken cancellationToken);
    Task SaveAsync(PairedDevice device, CancellationToken cancellationToken);
    Task RevokeAsync(string deviceId, CancellationToken cancellationToken);
    Task<IReadOnlyList<PairedDevice>> ListAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Inyección nativa. Windows la implementa con SendInput; los tests, con un doble.
/// </summary>
public interface IInputSink
{
    void MoveRelative(double dx, double dy);
    void MoveAbsolute(double x, double y);
    void Button(string button, bool down);
    void Scroll(double dx, double dy);
    void Key(int vk, bool down, int modifiers);
    void Text(string text);
    void Media(string action);
    void App(string action, string? id);
    void ClipboardText(string text);
    void Power(string action);
    void ReleaseAll();
}

public sealed record RemoteControlServerOptions
{
    public required string HostName { get; init; }
    public required HostIdentity Identity { get; init; }
    public int Port { get; init; } = 47820;
    public string? Mac { get; init; }
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(1);
    public TimeSpan HandshakeTimeout { get; init; } = TimeSpan.FromSeconds(10);
    public int Features { get; init; } = 1;
    public Func<bool>? PublicFirewallProvider { get; init; }
}

public sealed record ServerStatus(
    bool Running,
    int Port,
    string HostName,
    string Fingerprint,
    string? ActiveDeviceId,
    string? ActiveDeviceName,
    string? ClientAddress,
    LatencySnapshot Latency,
    string? LastError,
    DateTimeOffset? ConnectedSince);
