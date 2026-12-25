using System.Text.Json;
using DuoView.Audio;
using DuoView.Display;
using DuoView.Input;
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
    private CursorTracker? _cursor;
    private SoundRelay? _sound;
    private TouchInput? _touch;
    private bool _soundOnViewer;
    private bool _disposed;

    public int Fps { get; init; } = 30;
    public int Bitrate { get; init; } = 8_000_000;
    public bool SoftwareEncoder { get; init; }

    public bool IsStreaming { get { lock (_gate) return _pipeline is not null; } }

    /// <summary>Whether sound plays on the viewer. Without a viewer it always plays on the laptop.</summary>
    public bool SoundOnViewer
    {
        get { lock (_gate) return _soundOnViewer; }
        set
        {
            lock (_gate)
            {
                if (_soundOnViewer == value) return;
                _soundOnViewer = value;
                UpdateSound();
            }
            SendStats();
            SoundChanged?.Invoke();
        }
    }

    public event Action<bool>? StreamingChanged;
    public event Action? SoundChanged;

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
        viewer.MessageReceived += message => _touch?.Handle(message);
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
            {
                _pipeline = new VideoPipeline(() => _display.DeviceName, Fps, Bitrate, SoftwareEncoder, viewer.SendFrame);
                _cursor = new CursorTracker(() => _display.DeviceName, viewer.SendCursor, shape => SendShape(viewer, shape));
                _touch = new TouchInput(() => _display.DeviceName is { } name ? DisplaySettings.Bounds(name) : null);
                UpdateSound();
            }
            else if (state != Rtc.PeerState.Disconnected && state < Rtc.PeerState.Failed)
                return;
        }

        if (state == Rtc.PeerState.Connected) StreamingChanged?.Invoke(true);
        else if (state == Rtc.PeerState.Disconnected) StopPipeline();
        else CloseViewer();
    }

    private void UpdateSound()
    {
        if (_soundOnViewer && _pipeline is not null && _viewer is { } viewer) _sound ??= new SoundRelay(viewer.SendSound);
        else
        {
            _sound?.Dispose();
            _sound = null;
        }
    }

    private static bool SendShape(ViewerConnection viewer, CursorShape shape) =>
        viewer.SendControl(JsonSerializer.Serialize(new
        {
            type = "cursor",
            id = shape.Id,
            x = shape.HotspotX,
            y = shape.HotspotY,
            png = Convert.ToBase64String(shape.Png)
        }));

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
                encoder = stats.Encoder,
                soundOnViewer = _soundOnViewer
            }));
        }
    }

    private void StopPipeline()
    {
        VideoPipeline? pipeline;
        CursorTracker? cursor;
        TouchInput? touch;
        lock (_gate)
        {
            (pipeline, _pipeline) = (_pipeline, null);
            (cursor, _cursor) = (_cursor, null);
            (touch, _touch) = (_touch, null);
            UpdateSound();
        }
        if (pipeline is null) return;
        touch?.Dispose();
        cursor?.Dispose();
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
