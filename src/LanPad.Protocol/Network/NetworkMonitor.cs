using System.Net.NetworkInformation;

namespace LanPad.Protocol.Network;

/// <summary>
/// Avisa de cambios de dirección para reconstruir el inventario sin reiniciar la app.
/// No interpreta el medio: solo dice "las direcciones pueden haber cambiado".
/// </summary>
public sealed class NetworkMonitor : IDisposable
{
    private readonly object _gate = new();
    private bool _disposed;

    public NetworkMonitor()
    {
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
    }

    public event Action? Changed;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
    }

    private void OnNetworkAddressChanged(object? sender, EventArgs e) => Raise();

    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e) => Raise();

    private void Raise()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // Un suscriptor roto no puede tumbar el hilo de red de Windows.
        }
    }
}
