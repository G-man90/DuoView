using System.Diagnostics;
using System.Runtime.InteropServices;
using SharpGen.Runtime;

namespace DuoView.Video;

internal delegate void EncodedFrameHandler(ReadOnlySpan<byte> data, TimeSpan time);

/// <summary>How much to send.</summary>
internal sealed record Rate(int Fps, int Bitrate);

internal readonly record struct VideoStats(int Frames, long Bytes, double EncodeMs, string Encoder, int Width, int Height);

/// <summary>
/// Captures, converts and encodes on one thread, one frame at a time. Because
/// nothing is queued, a slow frame makes the next capture newer, never later.
/// </summary>
internal sealed class VideoPipeline : IDisposable
{
    private const int IdleTimeoutMs = 100;
    private const int RefineFrames = 8;

    private readonly Func<string?> _deviceName;
    private readonly bool _software;
    private readonly EncodedFrameHandler _send;
    private readonly Thread _thread;
    private readonly ManualResetEvent _stop = new(false);
    private volatile bool _keyframeRequested = true;
    private volatile Rate _rate;

    private readonly Lock _statsGate = new();
    private VideoStats _stats;
    private double _encodeTotal;

    public VideoPipeline(Func<string?> deviceName, Rate rate, bool software, EncodedFrameHandler send)
    {
        (_deviceName, _rate, _software, _send) = (deviceName, rate, software, send);
        _thread = new Thread(Run) { IsBackground = true, Name = "Video", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void RequestKeyframe() => _keyframeRequested = true;

    /// <summary>Applies from the next frame.</summary>
    public void Change(Rate rate) => _rate = rate;

    /// <summary>Totals since the previous call.</summary>
    public VideoStats TakeStats()
    {
        lock (_statsGate)
        {
            var result = _stats with { EncodeMs = _stats.Frames == 0 ? 0 : _encodeTotal / _stats.Frames };
            _stats = _stats with { Frames = 0, Bytes = 0 };
            _encodeTotal = 0;
            return result;
        }
    }

    private void Run()
    {
        while (!_stop.WaitOne(0))
        {
            try
            {
                Stream();
            }
            catch (Exception ex) when (ex is SharpGenException or COMException or InvalidOperationException)
            {
                // Expected on resolution changes, UAC prompts and the lock screen.
                Trace.WriteLine($"Capture restarted: {ex.Message}");
                _stop.WaitOne(250);
            }
        }
    }

    private void Stream()
    {
        var rate = _rate;
        using var capture = new ScreenCapture(
            _deviceName() ?? throw new InvalidOperationException("The display is not connected."));
        using var converter = new FrameConverter(capture);
        using var encoder = H264Encoder.Create(
            capture.Device, capture.Width, capture.Height, rate.Fps, rate.Bitrate, _software);
        using var pacer = new FramePacer(rate.Fps);

        lock (_statsGate)
            _stats = new VideoStats(0, 0, 0, encoder.Name, capture.Width, capture.Height);

        _keyframeRequested = true;
        var hasImage = false;
        var refine = 0;

        while (!_stop.WaitOne(0))
        {
            if (_rate != rate)
            {
                rate = _rate;
                encoder.Reconfigure(rate.Fps, rate.Bitrate);
                pacer.Fps = rate.Fps;
            }
            pacer.Wait();
            var changed = capture.TryCapture(IdleTimeoutMs);
            var started = Stopwatch.GetTimestamp();

            if (changed)
            {
                converter.Convert();
                hasImage = true;
                refine = RefineFrames;
            }
            else if (!hasImage || (!_keyframeRequested && refine-- <= 0))
            {
                refine = 0;
                continue;
            }

            var keyframe = _keyframeRequested;
            _keyframeRequested = false;

            var time = Stopwatch.GetElapsedTime(0, started);
            var data = encoder.Encode(converter.Image, time, keyframe);
            if (data.IsEmpty) continue;
            _send(data, time);
            var bytes = data.Length;

            lock (_statsGate)
            {
                _stats = _stats with { Frames = _stats.Frames + 1, Bytes = _stats.Bytes + bytes };
                _encodeTotal += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            }
        }
    }

    public void Dispose()
    {
        _stop.Set();
        _thread.Join();
        _stop.Dispose();
    }
}
