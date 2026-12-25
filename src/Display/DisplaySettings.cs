using System.Runtime.InteropServices;

namespace DuoView.Display;

/// <summary>Windows display configuration. Nothing here is specific to one driver.</summary>
internal static class DisplaySettings
{
    private const int CurrentSettings = -1;

    public static List<string> FindMonitors(string monitorId)
    {
        var found = new List<string>();
        for (uint i = 0; TryGetDevice(null, i, out var adapter); i++)
        {
            for (uint j = 0; TryGetDevice(adapter.DeviceName, j, out var monitor); j++)
            {
                if (monitor.DeviceID.StartsWith(monitorId, StringComparison.OrdinalIgnoreCase))
                    found.Add(adapter.DeviceName);
            }
        }
        return found;
    }

    public static List<DisplayMode> Modes(string device)
    {
        var modes = new List<DisplayMode>();
        var mode = NewMode();
        for (var i = 0; EnumDisplaySettingsW(device, i, ref mode); i++)
            modes.Add(new DisplayMode(mode.dmPelsWidth, mode.dmPelsHeight, mode.dmDisplayFrequency));
        return modes.Distinct().ToList();
    }

    /// <summary>Desktop bounds in physical pixels, or null if not part of the desktop.</summary>
    public static Rectangle? Bounds(string device)
    {
        var mode = NewMode();
        if (!EnumDisplaySettingsW(device, CurrentSettings, ref mode) || mode.dmPelsWidth == 0) return null;
        return new Rectangle(mode.dmPositionX, mode.dmPositionY, mode.dmPelsWidth, mode.dmPelsHeight);
    }

    public static void SetMode(string device, DisplayMode target)
    {
        const int width = 0x80000, height = 0x100000, frequency = 0x400000;
        const uint updateRegistry = 1;

        var mode = NewMode();
        if (EnumDisplaySettingsW(device, CurrentSettings, ref mode)
            && mode.dmPelsWidth == target.Width
            && mode.dmPelsHeight == target.Height
            && mode.dmDisplayFrequency == target.Hz) return;

        mode = NewMode();
        mode.dmFields = width | height | frequency;
        mode.dmPelsWidth = target.Width;
        mode.dmPelsHeight = target.Height;
        mode.dmDisplayFrequency = target.Hz;

        var result = ChangeDisplaySettingsExW(device, ref mode, 0, updateRegistry, 0);
        if (result != 0) throw new InvalidOperationException($"Windows rejected {target} (code {result}).");
    }

    /// <summary>Extends the desktop if Windows left the monitor off or mirrored the main screen.</summary>
    public static void EnsureExtended(string device)
    {
        const uint topologyExtend = 0x4, apply = 0x80;

        if (IsExtended(device)) return;

        var result = SetDisplayConfig(0, 0, 0, 0, topologyExtend | apply);
        if (result != 0) throw new InvalidOperationException($"Could not extend the desktop (code {result}).");

        for (var i = 0; i < 40 && !IsExtended(device); i++) Thread.Sleep(50);
        if (!IsExtended(device)) throw new TimeoutException("Windows did not extend the desktop.");
    }

    private static bool IsExtended(string device)
    {
        if (Bounds(device) is not { } bounds) return false;
        for (uint i = 0; TryGetDevice(null, i, out var other); i++)
        {
            if (other.DeviceName != device && Bounds(other.DeviceName) is { } area && area.Location == bounds.Location)
                return false;
        }
        return true;
    }

    private static bool TryGetDevice(string? parent, uint index, out DisplayDevice device)
    {
        device = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
        return EnumDisplayDevicesW(parent, index, ref device, 0);
    }

    private static DevMode NewMode() => new() { dmSize = (short)Marshal.SizeOf<DevMode>() };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType;
        public int dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevicesW(string? device, uint index, ref DisplayDevice info, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettingsW(string device, int index, ref DevMode mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsExW(
        string device, ref DevMode mode, nint window, uint flags, nint parameter);

    [DllImport("user32.dll")]
    private static extern int SetDisplayConfig(uint pathCount, nint paths, uint modeCount, nint modes, uint flags);
}
