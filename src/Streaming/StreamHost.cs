using System.Diagnostics;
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
    private readonly Lock _gate = new(), _choosing = new();
    private ViewerConnection? _viewer;
    private VideoPipeline? _pipeline;
    private CursorTracker? _cursor;
    private SoundRelay? _sound;
    private TouchInput? _touch;
    private StreamSettings _settings;
    private BitrateControl _bitrate;
    private readonly UsageMeter _meter = new();
    private VideoStats _video;
    private NetworkUsage? _network;
    private string? _page;
    private bool _soundOnViewer, _enabled = true, _touchEnabled = true;
    private bool _disposed;

    public bool SoftwareEncoder { get; init; }

    /// <summary>Long enough to use another iPad app without Windows moving every window back.</summary>
    public TimeSpan Linger { get; init; } = TimeSpan.FromMinutes(2);

    public bool IsStreaming { get { lock (_gate) return _pipeline is not null; } }

    /// <summary>Resolution, quality and frame rate. A change applies while streaming.</summary>
    public StreamSettings Settings
    {
        get { lock (_gate) return _settings; }
        set
        {
            // One at a time, or quick changes could leave the monitor on an earlier choice.
            lock (_choosing)
            {
                lock (_gate)
                {
                    if (_settings == value) return;
                    _settings = value;
                    _bitrate = new BitrateControl(value.MaxRate);
                    _pipeline?.Change(_bitrate.Current);
                }
                Changed?.Invoke();
                _display.SetMaxPixels(value.MaxPixels);
            }
        }
    }

    /// <summary>Applies a choice and keeps it for the next run.</summary>
    public void Choose(Func<StreamSettings, StreamSettings> change)
    {
        lock (_choosing)
        {
            var settings = change(Settings);
            settings.Save();
            Settings = settings;
        }
    }

    public Usage Usage
    {
        get
        {
            lock (_gate)
            {
                var stream = _pipeline is null ? null : new StreamUsage(
                    _video.Width, _video.Height, Math.Round(_meter.Fps, 1), Math.Round(_meter.Mbps, 1),
                    Math.Round(_bitrate.Current.Bitrate / 1e6, 1));
                var network = _network is null ? null : new NetworkUsage(
                    Math.Round(_network.RoundTripMs), Math.Round(_network.LossPercent, 1));
                return new Usage(Math.Round(_meter.CpuPercent, 1), Environment.WorkingSet >> 20, stream, network);
            }
        }
    }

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

    /// <summary>Raised when streaming, settings, sound, touch or <see cref="Enabled"/> changes.</summary>
    public event Action? Changed;

    public StreamHost(DisplaySession display, StreamSettings settings)
    {
        (_display, _settings, _bitrate) = (display, settings, new BitrateControl(settings.MaxRate));
        _display.SetMaxPixels(settings.MaxPixels);
        _display.Disconnected += CloseViewer;
        _statsTimer = new System.Threading.Timer(_ => { SendStats(); Measure(); }, null, 1000, 1000);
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
        viewer.MessageReceived += message => OnMessage(viewer, message);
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
                _bitrate = new BitrateControl(_settings.MaxRate);
                _pipeline = new VideoPipeline(
                    () => _display.DeviceName, _bitrate.Current, SoftwareEncoder, viewer.SendFrame);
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

    private void OnMessage(ViewerConnection viewer, string message)
    {
        if (message.StartsWith('{')) OnReport(viewer, message);
        else _touch?.Handle(message);
    }

    private void OnReport(ViewerConnection viewer, string message)
    {
        if (ViewerReport.Parse(message) is not { } report) return;
        double encodeMs;
        int taskbarTouches;
        lock (_gate)
        {
            if (viewer != _viewer || _pipeline is null) return;
            _network = new NetworkUsage(report.RoundTripMs, report.LossPercent);
            _bitrate.Report(report.Loss, report.RoundTripMs);
            _pipeline.Change(_bitrate.Current);
            (encodeMs, taskbarTouches) = (_video.EncodeMs, _touch?.TakeTaskbarTouches() ?? 0);
        }
        PerformanceLog.Add(Settings, Usage, report, encodeMs, taskbarTouches);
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

    private void Measure()
    {
        lock (_gate) _meter.Sample();
    }

    private void SendStats()
    {
        lock (_gate)
        {
            if (_pipeline is null || _viewer is null) return;
            var stats = _video = _pipeline.TakeStats();
            _meter.Add(stats.Frames, stats.Bytes);
            _viewer.SendControl(JsonSerializer.Serialize(new
            {
                type = "stats",
                at = Stopwatch.GetTimestamp(),
                maxMbps = Math.Round(_bitrate.Current.Bitrate / 1e6, 1),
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
            _network = null;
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
