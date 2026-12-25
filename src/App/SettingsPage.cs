using System.Diagnostics;
using DuoView.Network;
using DuoView.Streaming;

namespace DuoView.App;

/// <summary>Everything the tray menu can change, and what DuoView is using.</summary>
internal sealed class SettingsPage : Panel
{
    private const int ColumnWidth = 268;

    private static readonly int[] FrameRates = [30, 60];

    private readonly StreamHost _stream;
    private readonly Pairing _pairing;
    private readonly ChoiceBar _sound, _touch, _enabled, _resolution, _quality, _fps;
    private readonly LinkLabel _forget;
    private readonly Label _usage;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    public event Action? Closed;

    public SettingsPage(StreamHost stream, Pairing pairing, Action forgetDevices)
    {
        (_stream, _pairing) = (stream, pairing);
        BackColor = Theme.Paper;

        var title = NewLabel("Settings", Theme.Title(16), Theme.Ink);
        title.Location = new Point(24, 20);
        var back = NewLink("Back", () => Closed?.Invoke());
        back.AutoSize = false;
        back.TextAlign = ContentAlignment.MiddleRight;
        back.Bounds = new Rectangle(496, 22, 100, 26);

        var left = NewColumn(24);
        _sound = Add(left, "Play sound on", "Laptop", "Second screen");
        _touch = Add(left, "Touch from the iPad", "On", "Off");
        _enabled = Add(left, "Second screen", "On", "Off");
        _forget = NewLink("Forget paired iPads", forgetDevices);
        left.Controls.AddRange([NewLink("Windows display settings", OpenDisplaySettings), _forget]);

        var right = NewColumn(328);
        _resolution = Add(right, "Resolution", "Large text", "Balanced", "Sharp");
        _quality = Add(right, "Picture quality", "Low", "Standard", "High");
        _fps = Add(right, "Frame rate", "30 FPS", "60 FPS");
        _usage = NewLabel("", Theme.Text(8.5f), Theme.Muted);
        right.Controls.Add(_usage);
        Controls.AddRange([title, back, left, right]);

        _sound.Picked += choice => _stream.SoundOnViewer = choice == 1;
        _touch.Picked += choice => _stream.TouchEnabled = choice == 0;
        _enabled.Picked += choice => Task.Run(() => _stream.Enabled = choice == 0);
        _resolution.Picked += choice => Choose(s => s with { Resolution = (Resolution)choice });
        _quality.Picked += choice => Choose(s => s with { Quality = (Quality)choice });
        _fps.Picked += choice => Choose(s => s with { Fps = FrameRates[choice] });
        _timer.Tick += (_, _) => ShowUsage();
    }

    public void ShowState()
    {
        var settings = _stream.Settings;
        _sound.Show(_stream.SoundOnViewer ? 1 : 0);
        _touch.Show(_stream.TouchEnabled ? 0 : 1);
        _enabled.Show(_stream.Enabled ? 0 : 1);
        _resolution.Show((int)settings.Resolution);
        _quality.Show((int)settings.Quality);
        _fps.Show(Array.IndexOf(FrameRates, settings.Fps));
        _forget.Enabled = _pairing.HasDevices;
        ShowUsage();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        _timer.Enabled = Visible;
    }

    private void Choose(Func<StreamSettings, StreamSettings> change) => Task.Run(() => _stream.Choose(change));

    private void ShowUsage()
    {
        var usage = _stream.Usage;
        var text = $"Using {usage.CpuPercent:0.#}% of the processor and {usage.MemoryMb} MB of memory";
        text += usage.Stream is { } stream
            ? $"\nSending {stream.Width} x {stream.Height} at {stream.Fps:0} FPS, {stream.Mbps:0.0} of {stream.MaxMbps:0.#} Mbps"
            : "\nNo iPad is showing the screen";
        if (usage.Network is { } network) text += $"\nNetwork round trip {network.RoundTripMs:0} ms, {network.LossPercent:0.#}% lost";
        _usage.Text = text;
    }

    private static void OpenDisplaySettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true })?.Dispose();

    private static ChoiceBar Add(FlowLayoutPanel column, string name, params string[] labels)
    {
        var bar = new ChoiceBar(name, labels) { Size = new Size(ColumnWidth, 36), Margin = new Padding(0, 0, 0, 12) };
        column.Controls.AddRange([NewLabel(name, Theme.Text(9.5f), Theme.Ink), bar]);
        return bar;
    }

    private static FlowLayoutPanel NewColumn(int x) => new()
    {
        Bounds = new Rectangle(x, 64, ColumnWidth, 324),
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false
    };

    private static Label NewLabel(string text, Font font, Color color) => new()
    {
        Text = text,
        AutoSize = true,
        Font = font,
        ForeColor = color,
        MaximumSize = new Size(ColumnWidth, 0),
        Margin = new Padding(0, 0, 0, 6),
        UseMnemonic = false
    };

    private static LinkLabel NewLink(string text, Action clicked)
    {
        var link = new LinkLabel
        {
            Text = text,
            AutoSize = true,
            Font = Theme.Text(9.5f),
            LinkColor = Theme.Lagoon,
            Margin = new Padding(0, 0, 0, 6)
        };
        link.LinkClicked += (_, _) => clicked();
        return link;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
