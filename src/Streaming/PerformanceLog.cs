using System.Diagnostics;
using DuoView.Storage;

namespace DuoView.Streaming;

/// <summary>
/// Writes one line of numbers a second while an iPad shows the screen, so slow
/// moments can be explained later. It never records what is on the screen.
/// </summary>
internal static class PerformanceLog
{
    private const string FileName = "performance.csv", OldName = "performance.old.csv";
    private const string Header =
        "time,resolution,quality,fps limit,width,height,fps sent,fps shown,mbps,mbps limit," +
        "encode ms,round trip ms,latency ms,loss %,dropped,cpu %,memory mb,edge downs,edge ups,edge cancels,taskbar touches,lowest edge touch,page width,page height,full screen";
    private const long MaxBytes = 2_000_000;
    private const int MinGapMs = 900;

    private static readonly Lock Gate = new();
    private static long _last;
    private static bool _checked;

    public static void Add(StreamSettings settings, Usage usage, ViewerReport report, double encodeMs, int taskbarTouches)
    {
        if (usage.Stream is not { } stream) return;
        lock (Gate)
        {
            if (_last != 0 && Stopwatch.GetElapsedTime(_last).TotalMilliseconds < MinGapMs) return;
            _last = Stopwatch.GetTimestamp();
            var line = FormattableString.Invariant(
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss},{settings.Resolution},{settings.Quality},{settings.Fps},{stream.Width},{stream.Height},{stream.Fps},{report.ShownFps:0.#},{stream.Mbps},{stream.MaxMbps},{encodeMs:0.#},{report.RoundTripMs:0},{report.LatencyMs:0},{report.LossPercent:0.#},{report.Dropped:0},{usage.CpuPercent},{usage.MemoryMb},{report.EdgeDowns:0},{report.EdgeUps:0},{report.EdgeCancels:0},{taskbarTouches},{report.EdgeLowest:0},{report.PageWidth:0},{report.PageHeight:0},{report.FullScreen:0}\n");
            try
            {
                var file = new FileInfo(AppFolder.PathOf(FileName));
                if (file.Exists && (file.Length > MaxBytes || !HasHeader(file.FullName))) File.Move(file.FullName, AppFolder.PathOf(OldName), overwrite: true);
                file.Refresh();
                if (!file.Exists) line = Header + "\n" + line;
                File.AppendAllText(file.FullName, line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>A file from an older DuoView has other columns, so it is set aside once.</summary>
    private static bool HasHeader(string path)
    {
        if (_checked) return true;
        _checked = true;
        return File.ReadLines(path).FirstOrDefault() == Header;
    }
}
