namespace LanPad.Receiver.Services;

/// <summary>
/// Una sola instancia por sesión de Windows. El segundo proceso avisa y se cierra.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = "Local\\LanPad.Receiver";
    private const string EventName = "Local\\LanPad.ShowSettings";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _listenCts;
    private bool _ownsMutex;

    public event Action? ShowSettingsRequested;

    public bool TryAcquire()
    {
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            _showEvent.Set();
            _mutex.Dispose();
            _mutex = null;
            _showEvent.Dispose();
            _showEvent = null;
            return false;
        }

        return true;
    }

    public void Listen()
    {
        if (_showEvent is null)
        {
            return;
        }

        _listenCts = new CancellationTokenSource();
        var token = _listenCts.Token;
        _ = Task.Run(() =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (_showEvent.WaitOne(500))
                    {
                        ShowSettingsRequested?.Invoke();
                    }
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
            }
        }, token);
    }

    public void Dispose()
    {
        try
        {
            _listenCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (_ownsMutex)
        {
            try
            {
                _mutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
        }

        _mutex?.Dispose();
        _showEvent?.Dispose();
        _listenCts?.Dispose();
    }
}
