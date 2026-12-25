using System.IO.Pipes;
using System.Text.Json;
using DuoView.Streaming;

namespace DuoView.App;

/// <summary>
/// Lets other apps of the same Windows user control DuoView over a named pipe.
/// Each line in is a command and each line out is the state. See docs/control.md.
/// </summary>
internal sealed class RemoteControl(StreamHost stream, Action open, Action quit) : IDisposable
{
    public const string PipeName = "DuoView.Command";

    private readonly CancellationTokenSource _stop = new();

    public static bool Send(string command)
    {
        try
        {
            using var client = new NamedPipeClientStream(
                ".", PipeName, PipeDirection.InOut, PipeOptions.CurrentUserOnly);
            client.Connect(2000);
            using var reader = new StreamReader(client);
            client.Write(System.Text.Encoding.UTF8.GetBytes(command + "\n"));
            return reader.ReadLine() is not null;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Start() => _ = Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var pipe = new NamedPipeServerStream(
                    PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await pipe.WaitForConnectionAsync(_stop.Token);
                }
                catch
                {
                    await pipe.DisposeAsync();
                    throw;
                }
                _ = Task.Run(() => ServeAsync(pipe));
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250);
            }
        }
    });

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        await using var _ = pipe;
        using var reader = new StreamReader(pipe);
        await using var writer = new StreamWriter(pipe) { AutoFlush = true, NewLine = "\n" };
        using var turn = new SemaphoreSlim(1);
        var watching = false;
        var last = "";

        async Task WriteAsync(bool always, string? error = null)
        {
            await turn.WaitAsync();
            try
            {
                var state = Describe(error);
                if (!always && state == last) return;
                last = state;
                await writer.WriteLineAsync(state);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
            }
            finally
            {
                turn.Release();
            }
        }

        async void OnChanged() { try { await WriteAsync(always: false); } catch (ObjectDisposedException) { } }

        try
        {
            while (await reader.ReadLineAsync(_stop.Token) is { } command)
            {
                var known = true;
                switch (command.Trim())
                {
                    case "status": break;
                    case "open": open(); break;
                    case "sound laptop": stream.SoundOnViewer = false; break;
                    case "sound viewer": stream.SoundOnViewer = true; break;
                    case "touch on": stream.TouchEnabled = true; break;
                    case "touch off": stream.TouchEnabled = false; break;
                    case "connect": stream.Enabled = true; break;
                    case "disconnect": stream.Enabled = false; break;
                    case "watch" when !watching:
                        watching = true;
                        stream.Changed += OnChanged;
                        break;
                    case "quit":
                        await WriteAsync(always: true);
                        quit();
                        return;
                    default: known = false; break;
                }
                await WriteAsync(always: true, known ? null : "unknown command");
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
        }
        finally
        {
            stream.Changed -= OnChanged;
        }
    }

    private string Describe(string? error)
    {
        var state = new Dictionary<string, object>
        {
            ["version"] = 1,
            ["state"] = !stream.Enabled ? "off" : stream.IsStreaming ? "streaming" : "waiting",
            ["soundOnViewer"] = stream.SoundOnViewer,
            ["touch"] = stream.TouchEnabled
        };
        if (error is not null) state["error"] = error;
        return JsonSerializer.Serialize(state);
    }

    public void Dispose() => _stop.Cancel();
}
