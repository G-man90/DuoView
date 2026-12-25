using System.Drawing.Drawing2D;
using DuoView.Network;

namespace DuoView.App;

/// <summary>A drawing of the iPad with the code to scan, or a message, on its screen.</summary>
internal sealed class TabletView : Control
{
    private Image? _code;
    private string? _payload;
    private string _caption = "", _message = "";

    public TabletView()
    {
        DoubleBuffered = ResizeRedraw = true;
        BackColor = Theme.Lagoon;
        TabStop = false;
    }

    public void ShowCode(string payload, string caption)
    {
        AccessibleName = caption;
        (_caption, _message) = (caption, "");
        if (payload != _payload)
        {
            _payload = payload;
            _code?.Dispose();
            using var data = new MemoryStream(QrRenderer.Png(payload));
            using var image = Image.FromStream(data);
            _code = new Bitmap(image);
        }
        Invalidate();
    }

    public void ShowMessage(string message)
    {
        AccessibleName = message;
        (_caption, _message) = ("", message);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int Unit(int value) => LogicalToDeviceUnits(value);

        var height = Unit(218);
        var width = height * 5 / 4;
        var body = new Rectangle((Width - width) / 2, (Height - height) / 2 - Unit(12), width, height);
        Theme.Fill(graphics, body, Unit(17), Color.Black);
        var screen = Rectangle.Inflate(body, -Unit(10), -Unit(10));
        var waiting = _message.Length > 0;
        Theme.Fill(graphics, screen, Unit(8), waiting ? Color.FromArgb(24, 98, 117) : Color.White);

        if (waiting)
        {
            using var font = Theme.Title(12);
            TextRenderer.DrawText(graphics, _message, font, Rectangle.Inflate(screen, -Unit(24), -Unit(16)), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        if (_code is not null)
        {
            var side = screen.Height - Unit(8);
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.DrawImage(_code, screen.Left + (screen.Width - side) / 2, screen.Top + Unit(4), side, side);
        }
        using var small = Theme.Text(9);
        TextRenderer.DrawText(graphics, _caption, small,
            new Rectangle(0, body.Bottom + Unit(10), Width, Unit(26)), Theme.Pale, TextFormatFlags.HorizontalCenter);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _code?.Dispose();
        base.Dispose(disposing);
    }
}
