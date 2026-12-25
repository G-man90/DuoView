using System.Text.Json;
using DuoView.Audio;
using DuoView.Display;
using DuoView.Input;
using DuoView.Video;

namespace DuoView.Streaming;

/// <summary>
/// Streams the virtual monitor to one viewer. The monitor appears when a viewer
/// connects and goes away once the viewer has been gone for a while.
/// </summary>
internal sealed class StreamHost : IDisposable
{
    private readonly DisplaySession _display;
    private readonly System.Threading.Timer _statsTimer, _absence;
    private readonly SemaphoreSlim _offers = new(1);
    private readonly Lock _gate = new();
    private ViewerConnection? _viewer;
    private VideoPipeline? _pipeline;
    private CursorTracker? _cursor;
    private SoundRelay? _sound;
    private TouchInput? _touch;
    private string? _page;
    private bool _soundOnViewer, _enabled = true, _touchEnabled = true;
    private bool _disposed;

    public int Fps { get; init; } = 30;
    public int Bitrate { get; init; } = 8_000_000;
    public bool SoftwareEncoder { get; init; }

    /// <summary>Long enough to use another iPad app without Windows moving every window back.</summary>
    public TimeSpan Linger { get; init; } = TimeSpan.FromMinutes(2);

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
            Changed?.Invoke();
        }
    }

    /// <summary>Whether touches on the viewer reach the laptop.</summary>
    public bool TouchEnabled
    {
        get { lock (_gate) return _touchEnabled; }
        set
        {
            lock (_gate)
            {
                if (_touchEnabled == value) return;
                _touchEnabled = value;
                UpdateTouch();
            }
            SendStats();
            Changed?.Invoke();
        }
    }

    /// <summary>Whether viewers may connect. Turning it off removes the monitor.</summary>
    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate)
            {
                if (_enabled == value) return;
                _enabled = value;
            }
            if (!value) Reset();
            Changed?.Invoke();
        }
    }

    /// <summary>Raised when streaming, sound, touch or <see cref="Enabled"/> changes.</summary>
    public event Action? Changed;

    public StreamHost(DisplaySession display)
    {
        _display = display;
        _display.Disconnected += CloseViewer;
        _statsTimer = new System.Threading.Timer(_ => SendStats(), null, 1000, 1000);
        _absence = new System.Threading.Timer(_ => { if (!IsStreaming) _display.Disconnect(); });
    }

    /// <summary>
    /// Starts a new viewer and returns its connection offer, or null if another page is
    /// watching and this one did not ask to take over.
    /// </summary>
    public async Task<(string Id, string Sdp)?> OfferAsync(Size screen, string page, bool takeOver)
    {
        await _offers.WaitAsync();
        try
        {
            if (!Enabled) throw new InvalidOperationException("The second screen is turned off on the laptop.");
            if (!takeOver && IsStreaming && _page != page) return null;

            CloseViewer();
            _page = page;
            _absence.Change(Linger, Timeout.InfiniteTimeSpan);
            await Task.Run(() =>
            {
                _display.FitTo(screen);
                _display.Connect();
            });
            return await OfferAsync();
        }
        finally
        {
            _offers.Release();
        }
    }

    private async Task<(string Id, string Sdp)> OfferAsync()
    {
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
                UpdateTouch();
                UpdateSound();
                _absence.Change(Timeout.Infinite, Timeout.Infinite);
            }
            else if (state != Rtc.PeerState.Disconnected && state < Rtc.PeerState.Failed)
                return;
        }

        if (state == Rtc.PeerState.Connected) Changed?.Invoke();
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

    private void UpdateTouch()
    {
        if (_touchEnabled && _pipeline is not null)
            _touch ??= new TouchInput(() => _display.DeviceName is { } name ? DisplaySettings.Bounds(name) : null);
        else
        {
            _touch?.Dispose();
            _touch = null;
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
                soundOnViewer = _soundOnViewer,
                touch = _touchEnabled
            }));
        }
    }

    private void StopPipeline()
    {
        VideoPipeline? pipeline;
        CursorTracker? cursor;
        lock (_gate)
        {
            (pipeline, _pipeline) = (_pipeline, null);
            (cursor, _cursor) = (_cursor, null);
            UpdateTouch();
            UpdateSound();
            if (pipeline is not null && !_disposed) _absence.Change(Linger, Timeout.InfiniteTimeSpan);
        }
        if (pipeline is null) return;
        cursor?.Dispose();
        pipeline.Dispose();
        Changed?.Invoke();
    }

    /// <summary>Drops the viewer and the monitor. A paired viewer can reconnect straight away.</summary>
    public void Reset()
    {
        CloseViewer();
        _display.Disconnect();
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
        _absence.Dispose();
        _display.Disconnected -= CloseViewer;
        CloseViewer();
    }
}
