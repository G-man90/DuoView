using DuoView.App;
using DuoView.Audio;
using DuoView.Display;
using DuoView.Streaming;

namespace DuoView;

internal static class Program
{
    private const string QuitCommand = "quit";

    [STAThread]
    private static int Main(string[] args)
    {
        var quit = args.Contains("--quit");

        using var instance = new SingleInstance();
        if (!instance.Claim())
        {
            if (quit) return SingleInstance.Send(QuitCommand) ? 0 : 1;
            return 0;
        }
        if (quit) return 0;

        ApplicationConfiguration.Initialize();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        SpeakerMute.Recover();
        using var session = new DisplaySession(new ParsecDriver());
        using var stream = new StreamHost(session);
        var server = new WebServer(stream);
        using var app = new TrayApp(session, stream, server);
        instance.Listen(command =>
        {
            if (command == QuitCommand) app.Quit();
        });

        Application.Run(app);
        Task.Run(async () => await server.DisposeAsync()).Wait(TimeSpan.FromSeconds(2));
        return 0;
    }
}
