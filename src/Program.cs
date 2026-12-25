using DuoView.App;
using DuoView.Audio;
using DuoView.Display;
using DuoView.Network;
using DuoView.Storage;
using DuoView.Streaming;

namespace DuoView;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var quit = args.Contains("--quit");

        using var instance = new SingleInstance();
        if (!instance.IsFirst) return RemoteControl.Send(quit ? "quit" : "open") || !quit ? 0 : 1;
        if (quit) return 0;

        ApplicationConfiguration.Initialize();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        SpeakerMute.Recover();
        File.WriteAllText(AppFolder.PathOf("path.txt"), Environment.ProcessPath);

        using var session = new DisplaySession(new ParsecDriver());
        using var stream = new StreamHost(session, StreamSettings.Load());
        var pairing = new Pairing();
        var server = new WebServer(stream, pairing);
        using var app = new TrayApp(session, stream, server, pairing);
        using var control = new RemoteControl(stream, app.Open, app.Quit);
        control.Start();

        Application.Run(app);
        Task.Run(async () => await server.DisposeAsync()).Wait(TimeSpan.FromSeconds(2));
        return 0;
    }
}
