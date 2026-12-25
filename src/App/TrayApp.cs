using System.Diagnostics;
using DuoView.Display;

namespace DuoView.App;

internal sealed class TrayApp : ApplicationContext
{
    private readonly DisplaySession _session;
    private readonly SynchronizationContext _ui;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _connect;
    private readonly ToolStripMenuItem _disconnect;

    public TrayApp(DisplaySession session)
    {
        _session = session;
        _ui = SynchronizationContext.Current!;
        _session.Lost += () => _ui.Post(_ =>
        {
            ShowState(connected: false);
            Notify("The virtual display stopped", ToolTipIcon.Warning);
        }, null);

        _connect = new ToolStripMenuItem("Connect display", null, async (_, _) => await ConnectAsync());
        _disconnect = new ToolStripMenuItem("Disconnect display", null, async (_, _) => await DisconnectAsync());

        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            _connect,
            _disconnect,
            new ToolStripMenuItem("Windows display settings", null, (_, _) => OpenDisplaySettings()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Quit", null, (_, _) => ExitThread())
        ]);

        _icon = new NotifyIcon { Icon = SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
        ShowState(connected: false);
        _ = ConnectAsync();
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
        _connect.Enabled = !connected;
        _disconnect.Enabled = connected;
        _icon.Text = connected ? "DuoView: display connected" : "DuoView: no display";
    }

    private void Notify(string message, ToolTipIcon kind) => _icon.ShowBalloonTip(3000, "DuoView", message, kind);

    private static void OpenDisplaySettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true })?.Dispose();

    protected override void ExitThreadCore()
    {
        _icon.Visible = false;
        _session.Dispose();
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.ContextMenuStrip?.Dispose();
            _icon.Dispose();
        }
        base.Dispose(disposing);
    }
}
