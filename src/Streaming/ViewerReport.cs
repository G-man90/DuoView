using System.Diagnostics;
using System.Text.Json;

namespace DuoView.Streaming;

/// <summary>
/// The page's answer to each stats message: how the last second went on the iPad.
/// Edge counts are touches that began along the bottom, where iPadOS may keep them for itself.
/// </summary>
internal sealed record ViewerReport(
    double Loss, double RoundTripMs, double ShownFps, double LatencyMs, double Dropped,
    double EdgeDowns, double EdgeUps, double EdgeCancels)
{
    private const int MinPackets = 100;

    public double LossPercent => Loss * 100;

    public static ViewerReport? Parse(string message)
    {
        try
        {
            using var json = JsonDocument.Parse(message);
            var report = json.RootElement;
            var lost = Math.Max(0, report.GetProperty("lost").GetDouble());
            var packets = lost + report.GetProperty("received").GetDouble();
            return new ViewerReport(
                // A still picture sends so little that one lost packet says nothing about the network.
                packets < MinPackets ? 0 : lost / packets,
                Stopwatch.GetElapsedTime(report.GetProperty("at").GetInt64()).TotalMilliseconds,
                Optional("fps"), Optional("latency"), Optional("dropped"),
                Optional("edgeDowns"), Optional("edgeUps"), Optional("edgeCancels"));

            double Optional(string name) => report.TryGetProperty(name, out var value) ? value.GetDouble() : 0;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
