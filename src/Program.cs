using DuoView.App;
using DuoView.Display;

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

        using var session = new DisplaySession(new ParsecDriver());
        using var app = new TrayApp(session);
        instance.Listen(command =>
        {
            if (command == QuitCommand) app.Quit();
        });

        Application.Run(app);
        return 0;
    }
}
