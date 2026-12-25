namespace DuoView.Display;

/// <summary>Owns the one virtual monitor and sizes it for the client screen.</summary>
internal sealed class DisplaySession(IVirtualDisplayDriver driver) : IDisposable
{
    private const int MaxHz = 60;
    private const int SettleMs = 500;

    private readonly Lock _gate = new();
    private IVirtualMonitor? _monitor;
    private bool _disposed;

    public Size ClientScreen { get; private set; } = new(2224, 1668);
    public long MaxPixels { get; private set; } = 1_900_000;

    public bool IsDriverInstalled => driver.IsInstalled;

    public string? DeviceName => _monitor?.DeviceName;

    /// <summary>Raised whenever the monitor goes away, whatever the reason.</summary>
    public event Action? Disconnected;

    public DisplayMode? Connect()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_monitor is not null) return null;

            var monitor = driver.AddMonitor();
            try
            {
                var mode = Arrange(monitor);
                monitor.Lost += Disconnect;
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

    /// <summary>Changes the resolution to suit another screen, if a better one is available.</summary>
    public void FitTo(Size screen) => Fit(screen, null);

    /// <summary>Allows a sharper or coarser resolution for the same screen.</summary>
    public void SetMaxPixels(long maxPixels) => Fit(null, maxPixels);

    private void Fit(Size? screen, long? maxPixels)
    {
        lock (_gate)
        {
            ClientScreen = screen ?? ClientScreen;
            MaxPixels = maxPixels ?? MaxPixels;
            if (_monitor?.DeviceName is not { } device) return;
            var best = DisplayMode.Closest(DisplaySettings.Modes(device), ClientScreen, MaxPixels, MaxHz);
            if (best is { } mode && DisplaySettings.Bounds(device)?.Size != new Size(mode.Width, mode.Height))
                Arrange(_monitor);
        }
    }

    /// <summary>
    /// Extends the desktop at the best resolution. Windows may apply its own
    /// saved layout just after a monitor arrives, so this repeats until it holds.
    /// </summary>
    private DisplayMode? Arrange(IVirtualMonitor monitor)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (monitor.DeviceName is { } device && DisplaySettings.TryExtend(device))
            {
                var mode = DisplayMode.Closest(DisplaySettings.Modes(device), ClientScreen, MaxPixels, MaxHz);
                if (mode is not { } chosen) return null;

                var accepted = DisplaySettings.TrySetMode(device, chosen);
                Thread.Sleep(SettleMs);
                if (accepted && monitor.DeviceName == device
                    && DisplaySettings.Bounds(device)?.Size == new Size(chosen.Width, chosen.Height)) return mode;
            }
            else Thread.Sleep(SettleMs);
        }
        throw new InvalidOperationException("Windows would not switch on the virtual display.");
    }

    public void Disconnect()
    {
        IVirtualMonitor? monitor;
        lock (_gate) (monitor, _monitor) = (_monitor, null);
        if (monitor is null) return;
        Disconnected?.Invoke();
        monitor.Dispose();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Disconnect();
    }
}
