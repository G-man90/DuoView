using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DuoView.App;

internal static class Theme
{
    public static readonly Color Paper = Color.FromArgb(246, 249, 250);
    public static readonly Color Ink = Color.FromArgb(18, 38, 46);
    public static readonly Color Muted = Color.FromArgb(84, 106, 115);
    public static readonly Color Track = Color.FromArgb(221, 230, 233);
    public static readonly Color Lagoon = Color.FromArgb(15, 76, 92);
    public static readonly Color Pale = Color.FromArgb(207, 227, 232);

    private static readonly bool HasVariable = FontFamily.Families.Any(f => f.Name == "Segoe UI Variable Text");

    public static Font Text(float size, FontStyle style = FontStyle.Regular) =>
        new(HasVariable ? "Segoe UI Variable Text" : "Segoe UI", size, style);

    public static Font Title(float size) =>
        HasVariable ? new("Segoe UI Variable Display Semib", size) : new("Segoe UI Semibold", size);

    public static GraphicsPath Rounded(RectangleF area, float radius)
    {
        var path = new GraphicsPath();
        var size = radius * 2;
        path.AddArc(area.Left, area.Top, size, size, 180, 90);
        path.AddArc(area.Right - size, area.Top, size, size, 270, 90);
        path.AddArc(area.Right - size, area.Bottom - size, size, size, 0, 90);
        path.AddArc(area.Left, area.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics graphics, RectangleF area, float radius, Color color)
    {
        using var path = Rounded(area, radius);
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, path);
    }

    public static Icon AppIcon()
    {
        using var image = new Bitmap(64, 64);
        using (var graphics = Graphics.FromImage(image)) DrawScreens(graphics);
        return Icon.FromHandle(image.GetHicon());
    }

    /// <summary>iPadOS rounds the corners itself and turns see-through parts black.</summary>
    public static byte[] HomeScreenIcon()
    {
        using var image = new Bitmap(180, 180);
        using (var graphics = Graphics.FromImage(image))
        {
            graphics.Clear(Pale);
            graphics.TranslateTransform(26, 25);
            graphics.ScaleTransform(2, 2);
            DrawScreens(graphics);
        }
        using var file = new MemoryStream();
        image.Save(file, ImageFormat.Png);
        return file.ToArray();
    }

    /// <summary>A laptop screen with a second screen in front of it, 64 units wide.</summary>
    private static void DrawScreens(Graphics graphics)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Fill(graphics, new RectangleF(1, 8, 46, 36), 6, Color.FromArgb(86, 176, 196));
        Fill(graphics, new RectangleF(20, 22, 43, 35), 7, Color.White);
        Fill(graphics, new RectangleF(23, 25, 37, 29), 5, Lagoon);
    }
}
