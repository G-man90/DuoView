using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using DuoView.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace DuoView.Streaming;

/// <summary>Serves the viewer page over HTTPS and exchanges the WebRTC connection details.</summary>
internal sealed class WebServer(StreamHost stream) : IAsyncDisposable
{
    // Below the range where Hyper-V and WSL reserve ports at startup.
    private static readonly int[] Ports = [43318, 33318, 23318, 8318];

    private static readonly Dictionary<string, (string File, string Type)> Files = new()
    {
        ["/"] = ("index.html", MediaTypeNames.Text.Html),
        ["/app.js"] = ("app.js", MediaTypeNames.Text.JavaScript),
        ["/touch.js"] = ("touch.js", MediaTypeNames.Text.JavaScript),
        ["/style.css"] = ("style.css", MediaTypeNames.Text.Css)
    };

    private readonly string _key = Secrets.AccessKey();
    private WebApplication? _app;

    public int Port { get; private set; }

    /// <summary>The key sits after '#', so browsers never put it in a request line or a log.</summary>
    public string Url(string address) => $"https://{address}:{Port}/#{_key}";

    public async Task StartAsync()
    {
        Exception? failure = null;
        foreach (var port in Ports)
        {
            var app = Build(port);
            try
            {
                await app.StartAsync();
                (_app, Port) = (app, port);
                return;
            }
            catch (IOException ex)
            {
                failure = ex;
                await app.DisposeAsync();
            }
        }
        throw new InvalidOperationException("No port was free for the viewer page.", failure);
    }

    private WebApplication Build(int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = 64 * 1024;
            options.Limits.MaxConcurrentConnections = 32;
            options.ListenAnyIP(port, listen =>
            {
                listen.Protocols = HttpProtocols.Http1AndHttp2;
                listen.UseHttps(Certificate.Load());
            });
        });

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.CacheControl = "no-store";
            headers.ContentSecurityPolicy = "default-src 'self'; img-src data:; frame-ancestors 'none'";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";

            if (context.Request.Path.StartsWithSegments("/api") && !IsAuthorized(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            await next();
        });

        foreach (var (path, (file, type)) in Files)
            app.MapGet(path, () => Results.Stream(typeof(WebServer).Assembly.GetManifestResourceStream($"web/{file}")!, type));

        app.MapPost("/api/session", (Delegate)CreateSessionAsync);
        app.MapPost("/api/session/{id}/answer", AnswerAsync);
        app.MapPost("/api/sound", async (HttpRequest request) =>
        {
            var sound = await request.ReadFromJsonAsync<SoundRequest>();
            if (sound is null) return Results.BadRequest();
            stream.SoundOnViewer = sound.OnViewer;
            return Results.NoContent();
        });
        return app;
    }

    private async Task<IResult> CreateSessionAsync(HttpRequest request)
    {
        var screen = await request.ReadFromJsonAsync<ScreenRequest>();
        if (screen is not { Width: >= 320 and <= 8192, Height: >= 320 and <= 8192 }) return Results.BadRequest();

        try
        {
            var (id, sdp) = await stream.OfferAsync(new Size(screen.Width, screen.Height));
            return Results.Json(new { id, sdp });
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
        {
            return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    private async Task<IResult> AnswerAsync(string id, HttpRequest request)
    {
        var answer = await request.ReadFromJsonAsync<AnswerRequest>();
        if (string.IsNullOrEmpty(answer?.Sdp)) return Results.BadRequest();
        try
        {
            return stream.Answer(id, answer.Sdp) ? Results.NoContent() : Results.NotFound();
        }
        catch (InvalidOperationException)
        {
            return Results.BadRequest();
        }
    }

    private bool IsAuthorized(HttpRequest request) => CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(request.Headers.Authorization.ToString()),
        Encoding.UTF8.GetBytes($"Bearer {_key}"));

    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await _app.StopAsync(limit.Token);
        await _app.DisposeAsync();
        _app = null;
    }

    private sealed record ScreenRequest(int Width, int Height);
    private sealed record SoundRequest(bool OnViewer);
    private sealed record AnswerRequest(string Sdp);
}
