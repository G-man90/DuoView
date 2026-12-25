using System.ComponentModel;
using System.Net;
using System.Net.Mime;
using DuoView.App;
using DuoView.Network;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Logging;

namespace DuoView.Streaming;

/// <summary>
/// Serves the viewer page over HTTPS, pairs devices and exchanges WebRTC connection
/// details with the paired ones.
/// </summary>
internal sealed class WebServer(StreamHost stream, Pairing pairing) : IAsyncDisposable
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

    private readonly SiteCertificates _certificates = new();
    private readonly byte[] _icon = Theme.HomeScreenIcon();
    private WebApplication? _app;

    public int Port { get; private set; }

    /// <summary>The code sits after '#', so browsers never put it in a request line or a log.</summary>
    public string PairingUrl(string address) => $"https://{address}:{Port}/#pair-{pairing.Code}";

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
                listen.UseHttps(https => https.ServerCertificateSelector = (connection, _) =>
                    _certificates.For((connection?.LocalEndPoint as IPEndPoint)?.Address ?? IPAddress.Loopback));
            });
        });

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            var headers = context.Response.Headers;
            headers.CacheControl = "no-store";
            headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; frame-ancestors 'none'";
            headers.XContentTypeOptions = "nosniff";
            headers["Referrer-Policy"] = "no-referrer";

            if (context.Request.Path.StartsWithSegments("/api")
                && context.Request.Path != "/api/pair" && !IsPaired(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            await next();
        });

        foreach (var (path, (file, type)) in Files)
            app.MapGet(path, () => Results.Stream(typeof(WebServer).Assembly.GetManifestResourceStream($"web/{file}")!, type));

        app.MapGet("/icon.png", () => Results.Bytes(_icon, MediaTypeNames.Image.Png));
        app.MapGet("/duoview.cer", () => Results.Bytes(_certificates.PublicRoot, "application/x-x509-ca-cert"));

        app.MapPost("/api/pair", (Delegate)PairAsync);
        app.MapPost("/api/session", (Delegate)CreateSessionAsync);
        app.MapPost("/api/session/{id}/answer", AnswerAsync);
        app.MapPost("/api/sound", async (HttpRequest request) =>
        {
            var sound = await request.ReadFromJsonAsync<SoundRequest>();
            if (sound is null) return Results.BadRequest();
            stream.SoundOnViewer = sound.OnViewer;
            return Results.NoContent();
        });
        app.MapPost("/api/touch", async (HttpRequest request) =>
        {
            var touch = await request.ReadFromJsonAsync<TouchRequest>();
            if (touch is null) return Results.BadRequest();
            stream.TouchEnabled = touch.Enabled;
            return Results.NoContent();
        });
        return app;
    }

    /// <summary>A device that is already paired keeps the key it has.</summary>
    private async Task<IResult> PairAsync(HttpRequest request)
    {
        var body = await request.ReadFromJsonAsync<PairRequest>();
        if (body?.Code is null) return Results.BadRequest();
        var key = IsPaired(request) ? KeyFrom(request) : pairing.Pair(body.Code);
        return key is null ? Results.Unauthorized() : Results.Json(new { key });
    }

    private async Task<IResult> CreateSessionAsync(HttpRequest request)
    {
        var screen = await request.ReadFromJsonAsync<ScreenRequest>();
        if (screen is not { Width: >= 320 and <= 8192, Height: >= 320 and <= 8192, Page: not null }) return Results.BadRequest();

        try
        {
            var offer = await stream.OfferAsync(new Size(screen.Width, screen.Height), screen.Page, screen.TakeOver);
            return offer is var (id, sdp) ? Results.Json(new { id, sdp }) : Results.Conflict();
        }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or Win32Exception)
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

    private bool IsPaired(HttpRequest request) => pairing.IsPaired(KeyFrom(request));

    private static string KeyFrom(HttpRequest request)
    {
        const string scheme = "Bearer ";
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith(scheme, StringComparison.Ordinal) ? header[scheme.Length..] : "";
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        await _app.StopAsync(limit.Token);
        await _app.DisposeAsync();
        _app = null;
        _certificates.Dispose();
    }

    private sealed record PairRequest(string? Code);
    private sealed record ScreenRequest(int Width, int Height, string? Page, bool TakeOver);
    private sealed record SoundRequest(bool OnViewer);
    private sealed record TouchRequest(bool Enabled);
    private sealed record AnswerRequest(string Sdp);
}
