namespace DuoView.Display;

internal interface IVirtualDisplayDriver
{
    string Name { get; }
    bool IsInstalled { get; }
    IVirtualMonitor AddMonitor();
}

/// <summary>A connected monitor. Disposing it unplugs the monitor.</summary>
internal interface IVirtualMonitor : IDisposable
{
    /// <summary>GDI name such as \\.\DISPLAY5.</summary>
    string? DeviceName { get; }

    /// <summary>Raised on a background thread if the driver drops the monitor.</summary>
    event Action? Lost;
}
