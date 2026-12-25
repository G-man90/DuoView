using System.Text.Json;
using DuoView.Display;
using DuoView.Video;

namespace DuoView.Streaming;

/// <summary>Streams the virtual monitor to one viewer. Nothing is captured while nobody is watching.</summary>
internal sealed class StreamHost : IDisposable
{
    private readonly DisplaySession _display;
    private readonly System.Threading.Timer _statsTimer;
    private readonly Lock _gate = new();
    private ViewerConnection? _viewer;
    private VideoPipeline? _pipeline;
    private bool _disposed;

    public int Fps { get; init; } = 30;
    public int Bitrate { get; init; } = 8_000_000;
    public bool SoftwareEncoder { get; init; }

    public bool IsStreaming { get { lock (_gate) return _pipeline is not null; } }

    public event Action<bool>? StreamingChanged;

    public StreamHost(DisplaySession display)
    {
        _display = display;
        _display.Disconnected += CloseViewer;
        _statsTimer = new System.Threading.Timer(_ => SendStats(), null, 1000, 1000);
    }

    /// <summary>Starts a new viewer, replacing any current one, and returns its connection offer.</summary>
    public async Task<(string Id, string Sdp)> OfferAsync(Size screen)
    {
        if (_display.DeviceName is null) throw new InvalidOperationException("The display is not connected.");

        CloseViewer();
        _display.FitTo(screen);

        var viewer = new ViewerConnection();
        viewer.StateChanged += state => OnState(viewer, state);
        viewer.KeyframeRequested += () => _pipeline?.RequestKeyframe();

        lock (_gate)
        {
            if (_disposed)
            {
                viewer.Dispose();
                throw new ObjectDisposedException(nameof(StreamHost));
            }
            (var previous, _viewer) = (_viewer, viewer);
            if (previous is not null) ThreadPool.QueueUserWorkItem(_ => previous.Dispose());
        }
        return (viewer.Id, await viewer.CreateOfferAsync());
    }

    public bool Answer(string id, string sdp)
    {
        lock (_gate)
        {
            if (_viewer is null || _viewer.Id != id) return false;
            _viewer.AcceptAnswer(sdp);
            return true;
        }
    }

    private void OnState(ViewerConnection viewer, Rtc.PeerState state)
    {
        lock (_gate)
        {
            if (viewer != _viewer) return;
            if (state == Rtc.PeerState.Connected && _pipeline is null)
                _pipeline = new VideoPipeline(() => _display.DeviceName, Fps, Bitrate, SoftwareEncoder, viewer.SendFrame);
            else if (state != Rtc.PeerState.Disconnected && state < Rtc.PeerState.Failed)
                return;
        }

        if (state == Rtc.PeerState.Connected) StreamingChanged?.Invoke(true);
        else if (state == Rtc.PeerState.Disconnected) StopPipeline();
        else CloseViewer();
    }

    private void SendStats()
    {
        lock (_gate)
        {
            if (_pipeline is null || _viewer is null) return;
            var stats = _pipeline.TakeStats();
            _viewer.SendControl(JsonSerializer.Serialize(new
            {
                type = "stats",
                frames = stats.Frames,
                encodeMs = Math.Round(stats.EncodeMs, 1),
                encoder = stats.Encoder
            }));
        }
    }

    private void StopPipeline()
    {
        VideoPipeline? pipeline;
        lock (_gate) (pipeline, _pipeline) = (_pipeline, null);
        if (pipeline is null) return;
        pipeline.Dispose();
        StreamingChanged?.Invoke(false);
    }

    private void CloseViewer()
    {
        StopPipeline();
        ViewerConnection? viewer;
        lock (_gate) (viewer, _viewer) = (_viewer, null);
        viewer?.Dispose();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        _statsTimer.Dispose();
        _display.Disconnected -= CloseViewer;
        CloseViewer();
    }
}
