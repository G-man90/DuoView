using System.Diagnostics;
using System.Runtime.InteropServices;
using DuoView.Display;
using DuoView.Network;
using DuoView.Streaming;
using Microsoft.Win32;

namespace DuoView.App;

internal sealed class TrayApp : ApplicationContext
{
    private readonly DisplaySession _session;
    private readonly StreamHost _stream;
    private readonly WebServer _server;
    private readonly Pairing _pairing;
    private readonly SoftApHost _hotspot = new();
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _connect;
    private readonly ToolStripMenuItem _disconnect;
    private readonly ToolStripMenuItem _laptopSound;
    private readonly ToolStripMenuItem _viewerSound;
    private readonly ToolStripMenuItem _touch;
    private readonly ToolStripMenuItem _forget;
    private readonly Icon _picture = Theme.AppIcon();
    private ConnectWindow? _window;
    private bool _streaming, _restartHotspot;

    public TrayApp(DisplaySession session, StreamHost stream, WebServer server, Pairing pairing)
    {
        (_session, _stream, _server, _pairing) = (session, stream, server, pairing);
        _ui = SynchronizationContext.Current!;
        _stream.Changed += OnStreamChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _connect = new ToolStripMenuItem("Connect display", null, (_, _) => SetEnabled(true));
        _disconnect = new ToolStripMenuItem("Disconnect display", null, (_, _) => SetEnabled(false));
        _laptopSound = new ToolStripMenuItem("Sound on laptop", null, (_, _) => _stream.SoundOnViewer = false);
        _viewerSound = new ToolStripMenuItem("Sound on second screen", null, (_, _) => _stream.SoundOnViewer = true);
        _touch = new ToolStripMenuItem("Touch from the iPad", null, (_, _) => _stream.TouchEnabled = !_stream.TouchEnabled);
        _forget = new ToolStripMenuItem("Forget paired iPads", null, (_, _) => ForgetDevices());

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            new ToolStripMenuItem("Open DuoView", null, (_, _) => ShowWindow()),
            new ToolStripSeparator(),
            _laptopSound,
            _viewerSound,
            _touch,
            new ToolStripSeparator(),
            NewChoice("Resolution", s => s.Resolution, (s, value) => s with { Resolution = value },
                ("Large text", Resolution.LargeText), ("Balanced", Resolution.Balanced), ("Sharp", Resolution.Sharp)),
            NewChoice("Picture quality", s => s.Quality, (s, value) => s with { Quality = value },
                ("Low", Quality.Low), ("Standard", Quality.Standard), ("High", Quality.High)),
            NewChoice("Frame rate", s => s.Fps, (s, value) => s with { Fps = value }, ("30 FPS", 30), ("60 FPS", 60)),
            new ToolStripSeparator(),
            _connect,
            _disconnect,
            new ToolStripMenuItem("Windows display settings", null, (_, _) => OpenDisplaySettings()),
            _forget,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Quit", null, (_, _) => ExitThread())
        ]);
        menu.Opening += (_, _) => _forget.Enabled = _pairing.HasDevices;

        _icon = new NotifyIcon { Icon = _picture, ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => ShowWindow();
        ShowState();
        _ = StartAsync();
    }

    /// <summary>A submenu that ticks the current choice and saves a new one.</summary>
    private ToolStripMenuItem NewChoice<T>(
        string name, Func<StreamSettings, T> current, Func<StreamSettings, T, StreamSettings> pick, params (string Text, T Value)[] choices)
    {
        var menu = new ToolStripMenuItem(name);
        foreach (var (text, value) in choices)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => Task.Run(() =>
            {
                var settings = pick(_stream.Settings, value);
                settings.Save();
                _stream.Settings = settings;
            }));
            menu.DropDownOpening += (_, _) => item.Checked = Equals(current(_stream.Settings), value);
            menu.DropDownItems.Add(item);
        }
        return menu;
    }

    public void Open() => _ui.Post(_ => ShowWindow(), null);

    public void Quit() => _ui.Post(_ => ExitThread(), null);

    private async Task StartAsync()
    {
        if (!_session.IsDriverInstalled) Notify("The virtual display driver is not installed.", ToolTipIcon.Error);
        try
        {
            await _server.StartAsync();
            ShowWindow();
        }
        catch (Exception ex)
        {
            Notify(ex.Message, ToolTipIcon.Error);
        }
    }

    private void ShowWindow()
    {
        if (_server.Port == 0) return;
        if (_window is null)
        {
            _window = new ConnectWindow(_server, _stream, _pairing, _hotspot, _picture);
            _window.FormClosed += (_, _) => _window = null;
            _window.Show();
        }
        // Another app may have asked for the window, and Windows would leave it behind that app.
        _window.TopMost = true;
        _window.TopMost = false;
        _window.Activate();
    }

    private void OnStreamChanged() => _ui.Post(_ =>
    {
        ShowState();
        var streaming = _stream.IsStreaming;
        if (streaming == _streaming) return;
        _streaming = streaming;
        if (streaming) _window?.Close();

        // As with a video, the laptop's screens stay on while the iPad shows one.
        SetThreadExecutionState(Continuous | (streaming ? SystemRequired | DisplayRequired : 0));
    }, null);

    private void SetEnabled(bool enabled) => Task.Run(() => _stream.Enabled = enabled);

    /// <summary>Sleep breaks both the monitor and the hotspot. The iPad asks for them again afterwards.</summary>
    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange) return;
        _stream.Reset();
        if (e.Mode == PowerModes.Suspend)
        {
            _restartHotspot = _hotspot.State == SoftApState.Running;
            return;
        }
        if (!_restartHotspot) return;
        _restartHotspot = false;
        var (ssid, passphrase) = Secrets.Hotspot();
        _hotspot.Start(ssid, passphrase);
    }

    private void ForgetDevices()
    {
        var answer = MessageBox.Show(
            "Every iPad will have to scan the code again before it can connect.", "Forget paired iPads?",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (answer != DialogResult.OK) return;
        _pairing.ForgetAll();
        Task.Run(_stream.Reset);
    }

    private void ShowState()
    {
        _connect.Enabled = !_stream.Enabled;
        _disconnect.Enabled = _stream.Enabled;
        _laptopSound.Checked = !_stream.SoundOnViewer;
        _viewerSound.Checked = _stream.SoundOnViewer;
        _touch.Checked = _stream.TouchEnabled;
        _icon.Text = !_stream.Enabled ? "DuoView: display disconnected"
            : _stream.IsStreaming ? "DuoView: iPad connected"
            : "DuoView: waiting for the iPad";
    }

    private void Notify(string message, ToolTipIcon kind) => _icon.ShowBalloonTip(3000, "DuoView", message, kind);

    private static void OpenDisplaySettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true })?.Dispose();

    protected override void ExitThreadCore()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _stream.Changed -= OnStreamChanged;
        _icon.Visible = false;
        _window?.Close();
        _stream.Dispose();
        _session.Dispose();
        _hotspot.Dispose();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.ContextMenuStrip?.Dispose();
            _icon.Dispose();
            _picture.Dispose();
        }
        base.Dispose(disposing);
    }

    private const uint Continuous = 0x80000000, SystemRequired = 1, DisplayRequired = 2;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}
