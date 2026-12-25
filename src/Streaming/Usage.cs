using System.Diagnostics;

namespace DuoView.Streaming;

/// <summary>What the stream did in the last second.</summary>
internal sealed record StreamUsage(int Width, int Height, double Fps, double Mbps, double MaxMbps);

/// <summary>How the network did, as the viewer last reported.</summary>
internal sealed record NetworkUsage(double RoundTripMs, double LossPercent);

/// <summary>Processor use is a share of the whole laptop. The rest is null while nothing is shown.</summary>
internal sealed record Usage(double CpuPercent, long MemoryMb, StreamUsage? Stream, NetworkUsage? Network);

/// <summary>Works out rates from totals. Call <see cref="Sample"/> about once a second.</summary>
internal sealed class UsageMeter
{
    private TimeSpan _processor = Environment.CpuUsage.TotalTime;
    private long _since = Stopwatch.GetTimestamp();
    private int _frames;
    private long _bytes;

    public double CpuPercent { get; private set; }
    public double Fps { get; private set; }
    public double Mbps { get; private set; }

    public void Add(int frames, long bytes)
    {
        _frames += frames;
        _bytes += bytes;
    }

    public void Sample()
    {
        var seconds = Stopwatch.GetElapsedTime(_since).TotalSeconds;
        var processor = Environment.CpuUsage.TotalTime;
        CpuPercent = (processor - _processor).TotalSeconds / seconds / Environment.ProcessorCount * 100;
        Fps = _frames / seconds;
        Mbps = _bytes * 8 / seconds / 1e6;
        (_processor, _since, _frames, _bytes) = (processor, Stopwatch.GetTimestamp(), 0, 0);
    }
}
