namespace DuoView.Display;

internal readonly record struct DisplayMode(int Width, int Height, int Hz)
{
    private const double AspectTolerance = 0.01;

    public long Pixels => (long)Width * Height;

    public override string ToString() => $"{Width} x {Height} @ {Hz} Hz";

    /// <summary>
    /// The sharpest mode within the pixel budget whose shape is closest to the
    /// client screen. Portrait screens match landscape modes, since rotation is
    /// applied separately.
    /// </summary>
    public static DisplayMode? Closest(
        IEnumerable<DisplayMode> modes, Size screen, long maxPixels, int maxHz)
    {
        var target = Aspect(screen.Width, screen.Height);
        var candidates = modes
            .Where(m => m.Pixels <= maxPixels && m.Hz <= maxHz)
            .Select(m => (Mode: m, Error: Math.Abs(Math.Log(Aspect(m.Width, m.Height) / target))))
            .ToList();

        if (candidates.Count == 0) return null;

        var best = candidates.Min(c => c.Error);
        return candidates
            .Where(c => c.Error <= best + AspectTolerance)
            .OrderByDescending(c => c.Mode.Pixels)
            .ThenByDescending(c => c.Mode.Hz)
            .First().Mode;
    }

    private static double Aspect(int width, int height) =>
        (double)Math.Max(width, height) / Math.Min(width, height);
}
