using System.Diagnostics;
using System.Net.NetworkInformation;
using DuoView.Network;
using DuoView.Streaming;

namespace DuoView.App;

/// <summary>Shows the code the iPad scans, where sound plays and the settings page.</summary>
internal sealed class ConnectWindow : Form
{
    private const int TextWidth = 268;

    private readonly WebServer _server;
    private readonly StreamHost _stream;
    private readonly Pairing _pairing;
    private readonly SoftApHost _hotspot;
    private readonly SynchronizationContext _ui;

    private readonly TabletView _tablet = new() { Bounds = new Rectangle(316, 0, 304, 392) };
    private readonly Label _title = NewLabel(Theme.Title(16), Theme.Ink);
    private readonly ChoiceBar _network = new("Network", "Same Wi-Fi", "Laptop hotspot") { Size = new Size(TextWidth, 36) };
    private readonly ChoiceBar _step = new("Code to show", "1. Join hotspot", "2. Open DuoView") { Size = new Size(TextWidth, 36) };
    private readonly Label _instructions = NewLabel(Theme.Text(9.5f), Theme.Ink);
    private readonly Label _note = NewLabel(Theme.Text(8.5f), Theme.Muted);
    private readonly LinkLabel _fix = new()
    {
        AutoSize = true,
        Font = Theme.Text(9.5f),
        LinkColor = Theme.Lagoon,
        Margin = new Padding(0, 0, 0, 10)
    };
    private readonly ChoiceBar _sound = new("Play sound on", "Laptop", "Second screen") { Size = new Size(TextWidth, 36) };

    private readonly Label _touchLabel = NewLabel(Theme.Text(9.5f), Theme.Ink);
    private readonly ChoiceBar _touch = new("Touch from the iPad", "On", "Off") { Size = new Size(TextWidth, 36) };

    private readonly SettingsPage _settings;

    private bool _useHotspot, _joined;

    public bool ShowsSettings => _settings.Visible;

    public ConnectWindow(WebServer server, StreamHost stream, Pairing pairing, SoftApHost hotspot, Action forgetDevices, Icon icon)
    {
        (_server, _stream, _pairing, _hotspot, _ui) = (server, stream, pairing, hotspot, SynchronizationContext.Current!);
        _useHotspot = hotspot.State is SoftApState.Running or SoftApState.Starting;
        _joined = hotspot.HasDevices;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(620, 392);
        Text = "DuoView";
        Icon = icon;
        Font = Theme.Text(9.5f);
        BackColor = Theme.Paper;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        var top = NewColumn(new Rectangle(24, 20, TextWidth + 8, 280));
        _title.Margin = new Padding(0, 0, 0, 12);
        _network.Margin = new Padding(0, 0, 0, 8);
        _touchLabel.Text = "Touch from the iPad";
        _touchLabel.Margin = new Padding(0, 14, 0, 6);
        _step.Margin = new Padding(0, 0, 0, 10);
        top.Controls.AddRange([_title, _network, _step, _instructions, _fix, _note, _touchLabel, _touch]);

        var bottom = NewColumn(new Rectangle(24, 308, TextWidth + 8, 66));
        var soundLabel = NewLabel(Theme.Text(9.5f), Theme.Ink);
        soundLabel.Text = "Play sound on";
        var settings = new LinkLabel
        {
            Text = "Settings",
            TextAlign = ContentAlignment.TopRight,
            Bounds = new Rectangle(TextWidth - 90, 0, 90, 22),
            LinkColor = Theme.Lagoon
        };
        var soundRow = new Panel { Size = new Size(TextWidth, 24), Margin = Padding.Empty };
        soundRow.Controls.AddRange([soundLabel, settings]);
        _sound.Margin = Padding.Empty;
        bottom.Controls.AddRange([soundRow, _sound]);

        _settings = new SettingsPage(stream, pairing, forgetDevices) { Size = ClientSize, Visible = false };
        Controls.AddRange([top, bottom, _tablet, _settings]);

        void ShowSettings(bool show)
        {
            _settings.Visible = show;
            top.Visible = bottom.Visible = _tablet.Visible = !show;
            ShowState();
        }
        settings.LinkClicked += (_, _) => ShowSettings(true);
        _settings.Closed += () => ShowSettings(false);

        _network.Picked += UseHotspot;
        _step.Picked += step => { _joined = step == 1; ShowState(); };
        _sound.Picked += choice => _stream.SoundOnViewer = choice == 1;
        _touch.Picked += choice => _stream.TouchEnabled = choice == 0;
        _fix.LinkClicked += (_, _) => Open(_hotspot.FixUri);
        _hotspot.Changed += OnHotspotChanged;
        _stream.Changed += RefreshSoon;
        _pairing.Changed += RefreshSoon;
        NetworkChange.NetworkAddressChanged += OnAddressChanged;

        ShowState();
        ResumeLayout(true);
    }

    private void UseHotspot(int choice)
    {
        _useHotspot = choice == 1;
        _joined = false;
        if (!_useHotspot) _hotspot.Stop();
        else if (_hotspot.State is SoftApState.Stopped or SoftApState.Failed)
        {
            var (ssid, passphrase) = Secrets.Hotspot();
            _hotspot.Start(ssid, passphrase);
        }
        ShowState();
    }

    private void OnHotspotChanged() => _ui.Post(_ =>
    {
        if (IsDisposed) return;
        if (_hotspot.HasDevices) _joined = true;
        ShowState();
    }, null);

    private void OnAddressChanged(object? sender, EventArgs e) => RefreshSoon();

    private void RefreshSoon() => _ui.Post(_ => { if (!IsDisposed) ShowState(); }, null);

    private void ShowState()
    {
        var streaming = _stream.IsStreaming;
        var hosting = _useHotspot && _hotspot.State == SoftApState.Running;

        _title.Text = streaming ? "Your iPad is connected" : "Connect your iPad";
        _network.Visible = !streaming;
        _network.Show(_useHotspot ? 1 : 0);
        _step.Visible = hosting && !streaming;
        _step.Show(_joined ? 1 : 0);
        _fix.Visible = !streaming && _useHotspot && _hotspot is { State: SoftApState.Failed, FixUri: not null };
        _fix.Text = _hotspot.FixLabel;
        _touchLabel.Visible = _touch.Visible = streaming;
        _touch.Show(_stream.TouchEnabled ? 0 : 1);
        _sound.Show(_stream.SoundOnViewer ? 1 : 0);
        _note.Text = "";
        _settings.ShowState();

        if (streaming)
        {
            _instructions.Text = "Drag a window past the edge of your laptop screen to move it to the iPad.";
            _note.Text = "The floating button on the iPad has these controls too.";
            _tablet.ShowMessage("Showing your second screen");
        }
        else if (_useHotspot && !hosting)
        {
            var failed = _hotspot.State == SoftApState.Failed;
            _instructions.Text = failed ? _hotspot.Error : "Your laptop is making its own Wi-Fi network. No internet is needed.";
            _tablet.ShowMessage(failed ? "The hotspot did not start" : "Starting the hotspot...");
        }
        else if (hosting && !_joined)
        {
            _instructions.Text = "Point the iPad camera at this code and tap Join. No internet is needed.";
            _note.Text = $"To join by hand, choose {_hotspot.Ssid} in Wi-Fi settings.\nPassword: {_hotspot.Passphrase}";
            _tablet.ShowCode(QrRenderer.WifiPayload(_hotspot.Ssid!, _hotspot.Passphrase!), _hotspot.Ssid!);
        }
        else ShowPageCode(hosting);
    }

    private void ShowPageCode(bool hosting)
    {
        var address = hosting
            ? NetworkProbe.HotspotAddress
            : NetworkProbe.Addresses().Where(a => !a.IsVirtual).OrderBy(a => a.Ip.Equals(NetworkProbe.HotspotAddress)).FirstOrDefault()?.Ip;
        if (address is null)
        {
            _instructions.Text = "This laptop is not on Wi-Fi. Choose Laptop hotspot to connect without a network.";
            _tablet.ShowMessage("No Wi-Fi network");
            return;
        }

        _instructions.Text = hosting
            ? "Point the iPad camera at this code to open DuoView."
            : "Point the iPad camera at this code. If the page does not open, as at many schools, choose Laptop hotspot.";
        _note.Text = "This code pairs one iPad. After that, the iPad connects by itself when you open DuoView on it. " +
                     "If Safari warns that the connection is not private, tap Show Details, then visit this website.";
        _tablet.ShowCode(_server.PairingUrl(address), $"https://{address}:{_server.Port}");
    }

    private static void Open(string? uri)
    {
        if (uri is not null) Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
    }

    private static FlowLayoutPanel NewColumn(Rectangle bounds) => new()
    {
        Bounds = bounds,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false
    };

    private static Label NewLabel(Font font, Color color) => new()
    {
        AutoSize = true,
        Font = font,
        ForeColor = color,
        MaximumSize = new Size(TextWidth, 0),
        Margin = new Padding(0, 0, 0, 8),
        UseMnemonic = false
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hotspot.Changed -= OnHotspotChanged;
            _stream.Changed -= RefreshSoon;
            _pairing.Changed -= RefreshSoon;
            _pairing.ReplaceCode();
            NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        }
        base.Dispose(disposing);
    }
}
