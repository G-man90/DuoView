using System.Diagnostics;
using System.Net.NetworkInformation;
using DuoView.Network;
using DuoView.Streaming;

namespace DuoView.App;

/// <summary>Shows the codes the iPad scans, over the current Wi-Fi or the laptop's own hotspot.</summary>
internal sealed class ConnectWindow : Form
{
    private readonly WebServer _server;
    private readonly SoftApHost _hotspot;
    private readonly SynchronizationContext _ui;

    private readonly Label _heading = NewLabel(14, FontStyle.Bold);
    private readonly Label _message = NewLabel(10);
    private readonly TableLayoutPanel _codes = new() { AutoSize = true, ColumnCount = 2, Dock = DockStyle.Top };
    private readonly CodePanel _wifi = new();
    private readonly CodePanel _page = new();
    private readonly Button _hotspotButton = NewButton();
    private readonly Button _fixButton = NewButton();

    public ConnectWindow(WebServer server, SoftApHost hotspot)
    {
        (_server, _hotspot, _ui) = (server, hotspot, SynchronizationContext.Current!);

        Text = "DuoView";
        Font = new Font("Segoe UI", 10);
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        AutoScaleMode = AutoScaleMode.Dpi;
        Padding = new Padding(24);

        _codes.Controls.Add(_wifi, 0, 0);
        _codes.Controls.Add(_page, 1, 0);

        var note = NewLabel(9);
        note.ForeColor = Color.FromArgb(90, 90, 90);
        note.Text = "Safari will say the connection is not private, because this laptop made its own certificate. " +
                    "Tap Show Details, then visit this website.";

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top };
        buttons.Controls.AddRange([_hotspotButton, _fixButton]);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Fill };
        layout.Controls.AddRange([_heading, _message, _codes, note, buttons]);
        Controls.Add(layout);

        _hotspotButton.Click += (_, _) => ToggleHotspot();
        _fixButton.Click += (_, _) => Open(_hotspot.FixUri);
        _hotspot.Changed += RefreshSoon;
        NetworkChange.NetworkAddressChanged += OnAddressChanged;

        ShowState();
    }

    private void ToggleHotspot()
    {
        if (_hotspot.State is SoftApState.Running or SoftApState.Starting) _hotspot.Stop();
        else _hotspot.Start(Secrets.Ssid(), Secrets.Passphrase());
    }

    private void OnAddressChanged(object? sender, EventArgs e) => RefreshSoon();

    private void RefreshSoon() => _ui.Post(_ => { if (!IsDisposed) ShowState(); }, null);

    private void ShowState()
    {
        var hosting = _hotspot.State == SoftApState.Running;
        var address = hosting ? NetworkProbe.HotspotAddress
            : NetworkProbe.Addresses().FirstOrDefault(a => !a.IsVirtual)?.Ip;

        SuspendLayout();
        _heading.Text = "Connect your iPad";
        _message.Text = _hotspot.State switch
        {
            SoftApState.Running => "Scan both codes with the iPad camera, in order. No internet is needed.",
            SoftApState.Starting => "Starting the laptop hotspot...",
            SoftApState.Failed => _hotspot.Error,
            _ when address is null => "This laptop is not on a network. Use the laptop hotspot.",
            _ => "Scan with the iPad camera while both are on the same Wi-Fi. " +
                 "If the page does not open, as on many school networks, use the laptop hotspot."
        };

        _wifi.Visible = hosting;
        if (hosting)
        {
            _wifi.Set("1. Join the hotspot", $"{_hotspot.Ssid}\nPassword: {_hotspot.Passphrase}",
                QrRenderer.WifiPayload(_hotspot.Ssid!, _hotspot.Passphrase!));
        }

        _page.Visible = address is not null && _hotspot.State != SoftApState.Starting;
        if (address is not null)
            _page.Set(hosting ? "2. Open DuoView" : "Open DuoView", $"https://{address}:{_server.Port}", _server.Url(address));

        _hotspotButton.Text = _hotspot.State is SoftApState.Running or SoftApState.Starting
            ? "Stop hotspot"
            : "Use laptop hotspot";
        _fixButton.Visible = _hotspot is { State: SoftApState.Failed, FixUri: not null };
        _fixButton.Text = _hotspot.FixLabel;
        ResumeLayout(true);
    }

    private static void Open(string? uri)
    {
        if (uri is not null) Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
    }

    private static Label NewLabel(float size, FontStyle style = FontStyle.Regular) => new()
    {
        AutoSize = true,
        Font = new Font("Segoe UI", size, style),
        MaximumSize = new Size(560, 0),
        Margin = new Padding(3, 3, 3, 10)
    };

    private static Button NewButton() => new()
    {
        AutoSize = true,
        Padding = new Padding(10, 4, 10, 4),
        Margin = new Padding(3, 8, 8, 3)
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hotspot.Changed -= RefreshSoon;
            NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        }
        base.Dispose(disposing);
    }

    private sealed class CodePanel : TableLayoutPanel
    {
        private readonly Label _title = NewLabel(11, FontStyle.Bold);
        private readonly Label _details = NewLabel(10);
        private readonly PictureBox _code = new() { Size = new Size(250, 250), SizeMode = PictureBoxSizeMode.Zoom };
        private string? _payload;

        public CodePanel()
        {
            AutoSize = true;
            ColumnCount = 1;
            Controls.AddRange([_title, _code, _details]);
        }

        public void Set(string title, string details, string payload)
        {
            _title.Text = title;
            _details.Text = details;
            if (payload == _payload) return;

            _payload = payload;
            _code.Image?.Dispose();
            using var data = new MemoryStream(QrRenderer.Png(payload));
            using var image = Image.FromStream(data);
            _code.Image = new Bitmap(image);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _code.Image?.Dispose();
            base.Dispose(disposing);
        }
    }
}
