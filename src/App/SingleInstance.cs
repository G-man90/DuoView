using System.IO.Pipes;

namespace DuoView.App;

/// <summary>One process per session. Later launches pass a command to the first.</summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\DuoView.SingleInstance";
    private const string PipeName = "DuoView.Command";

    private readonly CancellationTokenSource _stop = new();
    private Mutex? _mutex;

    public bool Claim()
    {
        _mutex = new Mutex(false, MutexName, out var createdNew);
        return createdNew;
    }

    public static bool Send(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(2000);
            using var writer = new StreamWriter(client);
            writer.WriteLine(command);
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Listen(Action<string> onCommand) => _ = Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_stop.Token);
                using var reader = new StreamReader(server);
                if (await reader.ReadLineAsync(_stop.Token) is { } command) onCommand(command);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException)
            {
                await Task.Delay(250);
            }
        }
    });

    public void Dispose()
    {
        _stop.Cancel();
        _mutex?.Dispose();
    }
}
