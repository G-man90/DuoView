namespace DuoView.Display;

/// <summary>Owns the one virtual monitor and sizes it for the client screen.</summary>
internal sealed class DisplaySession(IVirtualDisplayDriver driver) : IDisposable
{
    private const int MaxHz = 60;

    private readonly Lock _gate = new();
    private IVirtualMonitor? _monitor;
    private bool _disposed;

    public Size ClientScreen { get; set; } = new(2224, 1668);
    public long MaxPixels { get; set; } = 1_900_000;

    public event Action? Lost;

    public DisplayMode? Connect()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_monitor is not null) return null;

            var monitor = driver.AddMonitor();
            try
            {
                DisplaySettings.EnsureExtended(monitor.DeviceName);

                var mode = DisplayMode.Closest(
                    DisplaySettings.Modes(monitor.DeviceName), ClientScreen, MaxPixels, MaxHz);
                if (mode is { } chosen) DisplaySettings.SetMode(monitor.DeviceName, chosen);

                monitor.Lost += OnLost;
                _monitor = monitor;
                return mode;
            }
            catch
            {
                monitor.Dispose();
                throw;
            }
        }
    }

    public void Disconnect()
    {
        lock (_gate)
        {
            _monitor?.Dispose();
            _monitor = null;
        }
    }

    private void OnLost()
    {
        Disconnect();
        Lost?.Invoke();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Disconnect();
        }
    }
}
