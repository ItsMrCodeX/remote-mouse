namespace LanPad.Protocol.Diagnostics;

/// <summary>
/// Punto temporal de trazas para diagnosticar latencia. El receptor lo conecta a su log.
/// </summary>
public static class ProtocolTrace
{
    public static Action<string>? Sink { get; set; }

    public static void Write(string message) => Sink?.Invoke(message);
}
