using System.Drawing.Drawing2D;

namespace DuoView.App;

/// <summary>Side-by-side options where one is always selected. One click switches.</summary>
internal sealed class ChoiceBar : Panel
{
    private readonly Option[] _options;

    /// <summary>Raised only when the user picks another option.</summary>
    public event Action<int>? Picked;

    public ChoiceBar(string name, params string[] labels)
    {
        AccessibleName = name;
        DoubleBuffered = ResizeRedraw = true;
        _options = labels.Select((label, index) =>
        {
            var option = new Option { Text = label, TabIndex = index };
            option.Click += (_, _) => Picked?.Invoke(index);
            return option;
        }).ToArray();
        Controls.AddRange(_options);
    }

    public void Show(int selected)
    {
        for (var i = 0; i < _options.Length; i++) _options[i].Checked = i == selected;
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        var gap = LogicalToDeviceUnits(4);
        var width = (Width - gap * 2) / _options.Length;
        for (var i = 0; i < _options.Length; i++)
            _options[i].Bounds = new Rectangle(gap + i * width, gap, width, Height - gap * 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Theme.Fill(e.Graphics, new RectangleF(0, 0, Width - 1, Height - 1), LogicalToDeviceUnits(10), Theme.Track);
    }

    private sealed class Option : RadioButton
    {
        public Option()
        {
            AutoSize = false;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var graphics = e.Graphics;
            graphics.Clear(Theme.Track);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var area = new RectangleF(1, 1, Width - 3, Height - 3);
            var radius = LogicalToDeviceUnits(7);
            if (Checked) Theme.Fill(graphics, area, radius, Theme.Lagoon);
            if (Focused && ShowFocusCues)
            {
                using var outline = Theme.Rounded(RectangleF.Inflate(area, -2, -2), radius);
                using var pen = new Pen(Checked ? Color.White : Theme.Lagoon, LogicalToDeviceUnits(2));
                graphics.DrawPath(pen, outline);
            }
            TextRenderer.DrawText(graphics, Text, Font, ClientRectangle, Checked ? Color.White : Theme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
