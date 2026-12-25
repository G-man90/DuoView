using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using DuoView.Streaming;

namespace DuoView.App;

/// <summary>
/// Lets other apps of the same Windows user control DuoView over a named pipe.
/// Each line in is a command and each line out is the state. See docs/control.md.
/// </summary>
internal sealed class RemoteControl(StreamHost stream, Action open, Action quit) : IDisposable
{
    public const string PipeName = "DuoView.Command";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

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

    /// <summary>Two listeners, so a client never finds the pipe missing while another connects.</summary>
    public void Start()
    {
        for (var i = 0; i < 2; i++) _ = Task.Run(ListenAsync);
    }

    private async Task ListenAsync()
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
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        await using var _ = pipe;
        using var reader = new StreamReader(pipe);
        await using var writer = new StreamWriter(pipe) { AutoFlush = true, NewLine = "\n" };
        using var turn = new SemaphoreSlim(1);
        var watching = false;
        var last = "";

        async Task WriteAsync(bool always, string? error = null, bool usage = false)
        {
            await turn.WaitAsync();
            try
            {
                var state = Describe(error, usage);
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
                var (known, usage) = (true, false);
                switch (command.Trim())
                {
                    case "status": break;
                    case "usage": usage = true; break;
                    case "open": open(); break;
                    case "sound laptop": stream.SoundOnViewer = false; break;
                    case "sound viewer": stream.SoundOnViewer = true; break;
                    case "touch on": stream.TouchEnabled = true; break;
                    case "touch off": stream.TouchEnabled = false; break;
                    case "resolution large": stream.Choose(s => s with { Resolution = Resolution.LargeText }); break;
                    case "resolution balanced": stream.Choose(s => s with { Resolution = Resolution.Balanced }); break;
                    case "resolution sharp": stream.Choose(s => s with { Resolution = Resolution.Sharp }); break;
                    case "quality low": stream.Choose(s => s with { Quality = Quality.Low }); break;
                    case "quality standard": stream.Choose(s => s with { Quality = Quality.Standard }); break;
                    case "quality high": stream.Choose(s => s with { Quality = Quality.High }); break;
                    case "fps 30": stream.Choose(s => s with { Fps = 30 }); break;
                    case "fps 60": stream.Choose(s => s with { Fps = 60 }); break;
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
                await WriteAsync(always: true, known ? null : "unknown command", usage);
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

    private string Describe(string? error, bool usage)
    {
        var settings = stream.Settings;
        var state = new Dictionary<string, object>
        {
            ["version"] = 1,
            ["state"] = !stream.Enabled ? "off" : stream.IsStreaming ? "streaming" : "waiting",
            ["soundOnViewer"] = stream.SoundOnViewer,
            ["touch"] = stream.TouchEnabled,
            ["resolution"] = settings.Resolution == Resolution.LargeText ? "large" : settings.Resolution,
            ["quality"] = settings.Quality,
            ["fps"] = settings.Fps
        };
        if (usage) state["usage"] = stream.Usage;
        if (error is not null) state["error"] = error;
        return JsonSerializer.Serialize(state, Json);
    }

    public void Dispose() => _stop.Cancel();
}
