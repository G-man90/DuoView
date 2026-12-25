using System.Diagnostics;
using DuoView.Display;
using DuoView.Network;
using DuoView.Streaming;

namespace DuoView.App;

internal sealed class TrayApp : ApplicationContext
{
    private readonly DisplaySession _session;
    private readonly StreamHost _stream;
    private readonly WebServer _server;
    private readonly SoftApHost _hotspot = new();
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _connect;
    private readonly ToolStripMenuItem _disconnect;
    private readonly ToolStripMenuItem _laptopSound;
    private readonly ToolStripMenuItem _viewerSound;
    private readonly Icon _picture = Theme.AppIcon();
    private ConnectWindow? _window;
    private bool _connected;

    public TrayApp(DisplaySession session, StreamHost stream, WebServer server)
    {
        (_session, _stream, _server) = (session, stream, server);
        _ui = SynchronizationContext.Current!;
        _stream.StreamingChanged += streaming => _ui.Post(_ =>
        {
            ShowState(_connected);
            if (streaming) _window?.Close();
        }, null);
        _stream.SoundChanged += () => _ui.Post(_ => ShowSound(), null);
        _session.Lost += () => _ui.Post(_ =>
        {
            ShowState(connected: false);
            Notify("The virtual display stopped", ToolTipIcon.Warning);
        }, null);

        _connect = new ToolStripMenuItem("Connect display", null, async (_, _) => await ConnectAsync());
        _disconnect = new ToolStripMenuItem("Disconnect display", null, async (_, _) => await DisconnectAsync());

        _laptopSound = new ToolStripMenuItem("Sound on laptop", null, (_, _) => _stream.SoundOnViewer = false);
        _viewerSound = new ToolStripMenuItem("Sound on second screen", null, (_, _) => _stream.SoundOnViewer = true);

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            new ToolStripMenuItem("Open DuoView", null, (_, _) => ShowWindow()),
            new ToolStripSeparator(),
            _laptopSound,
            _viewerSound,
            new ToolStripSeparator(),
            _connect,
            _disconnect,
            new ToolStripMenuItem("Windows display settings", null, (_, _) => OpenDisplaySettings()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Quit", null, (_, _) => ExitThread())
        ]);

        _icon = new NotifyIcon { Icon = _picture, ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => ShowWindow();
        ShowState(connected: false);
        ShowSound();
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        await ConnectAsync();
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
            _window = new ConnectWindow(_server, _stream, _hotspot, _picture);
            _window.FormClosed += (_, _) => _window = null;
            _window.Show();
        }
        _window.Activate();
    }

    public void Quit() => _ui.Post(_ => ExitThread(), null);

    private async Task ConnectAsync()
    {
        _connect.Enabled = false;
        try
        {
            var mode = await Task.Run(_session.Connect);
            ShowState(connected: true);
            if (mode is { } active) Notify($"Display connected at {active}", ToolTipIcon.Info);
        }
        catch (ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            ShowState(connected: false);
            Notify(ex.Message, ToolTipIcon.Error);
        }
    }

    private async Task DisconnectAsync()
    {
        _disconnect.Enabled = false;
        await Task.Run(_session.Disconnect);
        ShowState(connected: false);
    }

    private void ShowState(bool connected)
    {
        _connected = connected;
        _connect.Enabled = !connected;
        _disconnect.Enabled = connected;
        _icon.Text = !connected ? "DuoView: no display"
            : _stream.IsStreaming ? "DuoView: iPad connected"
            : "DuoView: waiting for the iPad";
    }

    private void ShowSound()
    {
        _laptopSound.Checked = !_stream.SoundOnViewer;
        _viewerSound.Checked = _stream.SoundOnViewer;
    }

    private void Notify(string message, ToolTipIcon kind) => _icon.ShowBalloonTip(3000, "DuoView", message, kind);

    private static void OpenDisplaySettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true })?.Dispose();

    protected override void ExitThreadCore()
    {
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
}
