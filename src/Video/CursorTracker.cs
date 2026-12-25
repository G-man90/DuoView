using System.Security.Cryptography;
using System.Runtime.InteropServices;
using DuoView.Display;

namespace DuoView.Video;

/// <summary>Cursor position in monitor pixels. Shape 0 means it is hidden or on another screen.</summary>
internal readonly record struct CursorPosition(int X, int Y, int Shape);

internal sealed record CursorShape(int Id, int HotspotX, int HotspotY, byte[] Png);

/// <summary>
/// Follows the mouse on one monitor. It is sent apart from the video, which never
/// contains it, so it moves without waiting for a frame and is never drawn twice.
/// </summary>
internal sealed class CursorTracker : IDisposable
{
    private const int SamplesPerSecond = 120, RepeatEvery = 30, MaxShapes = 64;

    private readonly Func<string?> _deviceName;
    private readonly Action<CursorPosition> _moved;
    private readonly Func<CursorShape, bool> _sendShape;
    private readonly Thread _thread;
    private readonly Dictionary<ulong, int> _shapes = [];
    private volatile bool _stopping;
    private int _nextShape;

    public CursorTracker(Func<string?> deviceName, Action<CursorPosition> moved, Func<CursorShape, bool> sendShape)
    {
        (_deviceName, _moved, _sendShape) = (deviceName, moved, sendShape);
        _thread = new Thread(Run) { IsBackground = true, Name = "Cursor", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Run()
    {
        using var pacer = new FramePacer(SamplesPerSecond);
        Rectangle? screen = null;
        CursorPosition last = default;
        nint handle = 0;
        var shape = 0;

        for (var tick = 0; !_stopping; tick++)
        {
            pacer.Wait();
            if (tick % SamplesPerSecond == 0) screen = _deviceName() is { } name ? DisplaySettings.Bounds(name) : null;

            var info = new CursorInfo { cbSize = Marshal.SizeOf<CursorInfo>() };
            if (!GetCursorInfo(ref info)) continue;

            CursorPosition current = default;
            if ((info.flags & 1) != 0 && screen is { } bounds && bounds.Contains(info.ptScreenPos))
            {
                if (info.hCursor != handle || shape == 0)
                {
                    shape = ShapeOf(info.hCursor);
                    handle = info.hCursor;
                }
                current = new CursorPosition(info.ptScreenPos.X - bounds.X, info.ptScreenPos.Y - bounds.Y, shape);
            }

            // Positions can be lost on the way, so the last one is repeated now and then.
            if (current == last && tick % RepeatEvery != 0) continue;
            last = current;
            _moved(current);
        }
    }

    private int ShapeOf(nint cursor)
    {
        if (CursorImage.Render(cursor) is not { } drawn) return 0;
        var hash = BitConverter.ToUInt64(SHA256.HashData(drawn.Png));
        if (_shapes.TryGetValue(hash, out var known)) return known;

        if (_shapes.Count >= MaxShapes) _shapes.Clear();
        var id = ++_nextShape;
        if (!_sendShape(new CursorShape(id, drawn.X, drawn.Y, drawn.Png))) return 0;
        return _shapes[hash] = id;
    }

    public void Dispose()
    {
        _stopping = true;
        _thread.Join();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int cbSize, flags;
        public nint hCursor;
        public Point ptScreenPos;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorInfo(ref CursorInfo info);
}
