using System.Runtime.InteropServices;
using System.Text.Json;

namespace DuoView.Input;

/// <summary>
/// Plays the viewer's fingers on one monitor as real touches, so Windows scrolls,
/// zooms and right-clicks just as it does on a touchscreen.
/// </summary>
internal sealed class TouchInput : IDisposable
{
    private const int MaxFingers = 10, HoldMs = 40;
    private const uint Touch = 2, DefaultFeedback = 1;
    private const uint InRange = 0x2, InContact = 0x4, Canceled = 0x8000;
    private const uint Down = 0x10000, Update = 0x20000, Up = 0x40000;

    private readonly Func<Rectangle?> _monitor;
    private readonly Lock _gate = new();
    private readonly Dictionary<long, Finger> _fingers = [];
    private readonly System.Threading.Timer _hold;
    private readonly nint _device;
    private bool _disposed;
    private int _taskbarTouches;

    private sealed class Finger(uint slot)
    {
        public readonly uint Slot = slot;
        public Point Position;
        public uint Flags;
    }

    public TouchInput(Func<Rectangle?> monitor)
    {
        _monitor = monitor;
        _device = CreateSyntheticPointerDevice(Touch, MaxFingers, DefaultFeedback);
        _hold = new System.Threading.Timer(_ => Hold());
    }

    /// <summary>
    /// Accepts one moment of touch as [[finger, "down" | "move" | "up" | "cancel", x, y], ...].
    /// Positions run from 0 to 1 across the monitor.
    /// </summary>
    public void Handle(string message)
    {
        List<(long Id, string? Kind, double X, double Y)> changes = [];
        try
        {
            using var json = JsonDocument.Parse(message);
            foreach (var item in json.RootElement.EnumerateArray())
                changes.Add((item[0].GetInt64(), item[1].GetString(), item[2].GetDouble(), item[3].GetDouble()));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IndexOutOfRangeException or FormatException)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed || _device == 0 || _monitor() is not { } bounds) return;
            foreach (var (id, kind, x, y) in changes)
                if (double.IsFinite(x) && double.IsFinite(y)) Apply(id, kind, Place(bounds, x, y));
            Send();
        }
    }

    private void Apply(long id, string? kind, Point position)
    {
        if (!_fingers.TryGetValue(id, out var finger))
        {
            if (kind != "down" || _fingers.Count == MaxFingers) return;
            var slot = Enumerable.Range(0, MaxFingers).First(n => _fingers.Values.All(f => f.Slot != n));
            if (IsTaskbar(position)) _taskbarTouches++;
            _fingers[id] = new Finger((uint)slot) { Position = position, Flags = Down | InRange | InContact };
            return;
        }

        // Windows ignores a finger that lifts away from where it was last seen.
        if (kind == "move") finger.Position = position;
        else if (kind == "up") finger.Flags = Up;
        else if (kind == "cancel") finger.Flags = Up | Canceled;
    }

    /// <summary>Windows drops a finger it stops hearing about, so one held still is repeated.</summary>
    private void Hold()
    {
        lock (_gate)
            if (!_disposed) Send();
    }

    /// <summary>Touches that began on a taskbar with nothing in front of it, since the previous call.</summary>
    public int TakeTaskbarTouches()
    {
        lock (_gate)
        {
            var count = _taskbarTouches;
            _taskbarTouches = 0;
            return count;
        }
    }

    private static bool IsTaskbar(Point position)
    {
        const uint root = 2;
        position.Offset(SystemInformation.VirtualScreen.Location);
        var name = new char[32];
        var length = GetClassNameW(GetAncestor(WindowFromPoint(position), root), name, name.Length);
        return new string(name, 0, length) is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    /// <summary>Every finger on the screen has to be in each update.</summary>
    private void Send()
    {
        if (_fingers.Count == 0) return;
        var contacts = _fingers.Values.Select(f => new Contact
        {
            Type = Touch,
            PointerType = Touch,
            PointerId = f.Slot,
            Flags = f.Flags,
            Position = f.Position
        }).ToArray();

        if (!InjectSyntheticPointerInput(_device, contacts, (uint)contacts.Length)) _fingers.Clear();

        foreach (var (id, finger) in _fingers.ToArray())
        {
            if ((finger.Flags & Up) != 0) _fingers.Remove(id);
            else finger.Flags = Update | InRange | InContact;
        }
        _hold.Change(_fingers.Count > 0 ? HoldMs : Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Touches count from the top left of all monitors together, not of the main one.</summary>
    private static Point Place(Rectangle monitor, double x, double y)
    {
        var desktop = SystemInformation.VirtualScreen;
        return new Point(
            monitor.X - desktop.X + (int)(Math.Clamp(x, 0, 1) * (monitor.Width - 1) + 0.5),
            monitor.Y - desktop.Y + (int)(Math.Clamp(y, 0, 1) * (monitor.Height - 1) + 0.5));
    }

    /// <summary>Lifts every finger if the viewer left in the middle of a touch.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var finger in _fingers.Values) finger.Flags = Up | Canceled;
            Send();
            _disposed = true;
            _hold.Dispose();
            if (_device != 0) DestroySyntheticPointerDevice(_device);
        }
    }

    /// <summary>POINTER_TYPE_INFO holding a POINTER_TOUCH_INFO, with only the fields DuoView sets.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 152)]
    private struct Contact
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public uint PointerType;
        [FieldOffset(12)] public uint PointerId;
        [FieldOffset(20)] public uint Flags;
        [FieldOffset(40)] public Point Position;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateSyntheticPointerDevice(uint pointerType, uint maxCount, uint mode);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InjectSyntheticPointerInput(nint device, [In] Contact[] contacts, uint count);

    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint window, [Out] char[] name, int size);

    [DllImport("user32.dll")]
    private static extern void DestroySyntheticPointerDevice(nint device);
}
