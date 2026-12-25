using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DuoView.Video;

/// <summary>Holds a steady frame rate with a high-resolution timer, without raising the system timer rate.</summary>
internal sealed class FramePacer : IDisposable
{
    private long _interval;
    private readonly WaitHandle _timer;
    private long _next = Stopwatch.GetTimestamp();

    public int Fps { set => _interval = Stopwatch.Frequency / value; }

    public FramePacer(int fps)
    {
        const uint highResolution = 0x2, allAccess = 0x1F0003;

        Fps = fps;
        var handle = CreateWaitableTimerExW(0, null, highResolution, allAccess);
        if (handle == 0) throw new Win32Exception();
        _timer = new EventWaitHandle(false, EventResetMode.AutoReset)
        {
            SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true)
        };
    }

    public void Wait()
    {
        var now = Stopwatch.GetTimestamp();
        var remaining = _next - now;
        if (remaining > 0)
        {
            var due = -Math.Max(1, remaining * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
            if (SetWaitableTimer(_timer.SafeWaitHandle, in due, 0, 0, 0, false)) _timer.WaitOne();
        }
        _next = Math.Max(_next, now - _interval) + _interval;
    }

    public void Dispose() => _timer.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(
        SafeWaitHandle timer, in long dueTime, int period, nint routine, nint argument,
        [MarshalAs(UnmanagedType.Bool)] bool resume);
}
