using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DuoView.Video;

/// <summary>Turns a Windows cursor into a PNG.</summary>
internal static class CursorImage
{
    // Marks pixels that invert what is below them, which a browser cannot do.
    private static readonly Color Inverted = Color.FromArgb(1, 2, 3, 4);

    public static (int X, int Y, byte[] Png)? Render(nint cursor)
    {
        if (!GetIconInfo(cursor, out var icon)) return null;
        try
        {
            if (GetObjectW(icon.hbmMask, Marshal.SizeOf<BitmapInfo>(), out var mask) == 0) return null;

            using var image = icon.hbmColor == 0
                ? FromMask(icon.hbmMask, mask.bmWidth, mask.bmHeight / 2)
                : FromColor(cursor, mask.bmWidth, mask.bmHeight);
            OutlineInverted(image);
            using var png = new MemoryStream();
            image.Save(png, ImageFormat.Png);
            return ((int)icon.xHotspot, (int)icon.yHotspot, png.ToArray());
        }
        finally
        {
            DeleteObject(icon.hbmMask);
            if (icon.hbmColor != 0) DeleteObject(icon.hbmColor);
        }
    }

    /// <summary>A two-colour cursor: the top half says what to keep, the bottom half what to flip.</summary>
    private static Bitmap FromMask(nint mask, int width, int height)
    {
        using var source = Image.FromHbitmap(mask);
        return Build(width, height, (x, y) =>
        {
            var keep = source.GetPixel(x, y).G > 127;
            var flip = source.GetPixel(x, y + height).G > 127;
            return keep ? flip ? Inverted : Color.Transparent : flip ? Color.White : Color.Black;
        });
    }

    /// <summary>Drawing on black and on white and comparing the two gives the transparency.</summary>
    private static Bitmap FromColor(nint cursor, int width, int height)
    {
        using var black = Draw(cursor, width, height, Color.Black);
        using var white = Draw(cursor, width, height, Color.White);
        return Build(width, height, (x, y) =>
        {
            var (dark, light) = (black.GetPixel(x, y), white.GetPixel(x, y));
            if (dark.G > light.G) return Inverted;

            var alpha = 255 - (light.G - dark.G);
            if (alpha == 0) return Color.Transparent;
            int Channel(int value) => Math.Min(255, value * 255 / alpha);
            return Color.FromArgb(alpha, Channel(dark.R), Channel(dark.G), Channel(dark.B));
        });
    }

    /// <summary>Black with a white edge stays visible on any background.</summary>
    private static void OutlineInverted(Bitmap image)
    {
        var inverted = new List<Point>();
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
                if (image.GetPixel(x, y) == Inverted) inverted.Add(new Point(x, y));
        }

        var bounds = new Rectangle(Point.Empty, image.Size);
        foreach (var point in inverted)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var near = new Point(point.X + dx, point.Y + dy);
                    if (bounds.Contains(near) && image.GetPixel(near.X, near.Y).A == 0)
                        image.SetPixel(near.X, near.Y, Color.White);
                }
            }
        }
        foreach (var point in inverted) image.SetPixel(point.X, point.Y, Color.Black);
    }

    private static Bitmap Build(int width, int height, Func<int, int, Color> pixel)
    {
        var image = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++) image.SetPixel(x, y, pixel(x, y));
        }
        return image;
    }

    private static Bitmap Draw(nint cursor, int width, int height, Color background)
    {
        const int normal = 3;
        var image = new Bitmap(width, height, PixelFormat.Format32bppRgb);
        using var graphics = Graphics.FromImage(image);
        graphics.Clear(background);
        var target = graphics.GetHdc();
        DrawIconEx(target, 0, 0, cursor, width, height, 0, 0, normal);
        graphics.ReleaseHdc(target);
        return image;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int fIcon;
        public uint xHotspot, yHotspot;
        public nint hbmMask, hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public nint bmBits;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(nint icon, out IconInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DrawIconEx(
        nint target, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);

    [DllImport("gdi32.dll")]
    private static extern int GetObjectW(nint handle, int size, out BitmapInfo info);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);
}
