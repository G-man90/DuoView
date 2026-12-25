using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DuoView.Audio;
using DuoView.Video;

namespace DuoView.Streaming;

/// <summary>
/// One encrypted WebRTC connection to a viewer. Only local network addresses
/// are offered. A viewer whose own address is hidden behind mDNS still connects,
/// because it contacts the laptop first and its real address is learned then.
/// </summary>
internal sealed class ViewerConnection : IDisposable
{
    private const byte PayloadType = 96, SoundPayloadType = 111, PlayoutDelayExtension = 1;
    private const int ClockRate = 90_000;

    private static readonly ConcurrentDictionary<int, ViewerConnection> ByHandle = new();

    private readonly TaskCompletionSource _gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly int _peer, _track, _sound, _channel, _cursor;
    private readonly nint _name;
    private int _cursorSequence;
    private int _disposed;

    public string Id { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));

    public event Action<Rtc.PeerState>? StateChanged;
    public event Action? KeyframeRequested;
    public event Action<string>? MessageReceived;

    public unsafe ViewerConnection()
    {
        _name = Marshal.StringToCoTaskMemUTF8("duoview");
        _peer = Rtc.Check(Rtc.rtcCreatePeerConnection(new Rtc.Configuration
        {
            DisableAutoNegotiation = 1,
            ForceMediaTransport = 1
        }));
        ByHandle[_peer] = this;

        try
        {
            Rtc.Check(Rtc.rtcSetStateChangeCallback(_peer, &OnState));
            Rtc.Check(Rtc.rtcSetGatheringStateChangeCallback(_peer, &OnGathering));

            var ssrc = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)) | 1;
            _track = Rtc.Check(Rtc.rtcAddTrack(_peer, VideoDescription(ssrc)));
            ByHandle[_track] = this;

            Rtc.Check(Rtc.rtcSetH264Packetizer(_track, new Rtc.PacketizerInit
            {
                Ssrc = ssrc,
                Cname = _name,
                PayloadType = PayloadType,
                ClockRate = ClockRate,
                NalSeparator = Rtc.AnyStartCode,
                PlayoutDelayId = PlayoutDelayExtension
            }));
            Rtc.Check(Rtc.rtcChainRtcpSrReporter(_track));
            Rtc.Check(Rtc.rtcChainRtcpNackResponder(_track, 1024));
            Rtc.Check(Rtc.rtcChainPliHandler(_track, &OnKeyframeRequest));

            var soundSsrc = ssrc ^ 0x5A5A5A5A;
            _sound = Rtc.Check(Rtc.rtcAddTrack(_peer, SoundDescription(soundSsrc)));
            Rtc.Check(Rtc.rtcSetOpusPacketizer(_sound, new Rtc.PacketizerInit
            {
                Ssrc = soundSsrc,
                Cname = _name,
                PayloadType = SoundPayloadType,
                ClockRate = SoundRelay.SampleRate
            }));
            Rtc.Check(Rtc.rtcChainRtcpSrReporter(_sound));

            _channel = Rtc.Check(Rtc.rtcCreateDataChannel(_peer, "control"));
            ByHandle[_channel] = this;
            Rtc.Check(Rtc.rtcSetMessageCallback(_channel, &OnMessage));
            _cursor = Rtc.Check(Rtc.rtcCreateDataChannelEx(_peer, "cursor",
                new Rtc.ChannelInit { Unordered = 1, Unreliable = 1 }));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static string VideoDescription(uint ssrc) => string.Join("\r\n",
        $"m=video 9 UDP/TLS/RTP/SAVPF {PayloadType}",
        "c=IN IP4 0.0.0.0",
        "a=mid:video",
        "a=sendonly",
        "a=rtcp-mux",
        $"a=extmap:{PlayoutDelayExtension} http://www.webrtc.org/experiments/rtp-hdrext/playout-delay",
        $"a=rtpmap:{PayloadType} H264/{ClockRate}",
        $"a=fmtp:{PayloadType} profile-level-id=42e01f;packetization-mode=1;level-asymmetry-allowed=1",
        $"a=rtcp-fb:{PayloadType} nack",
        $"a=rtcp-fb:{PayloadType} nack pli",
        $"a=ssrc:{ssrc} cname:duoview",
        $"a=ssrc:{ssrc} msid:duoview screen",
        "a=msid:duoview screen",
        "");

    // A separate media stream, so browsers do not delay the picture to match the sound.
    private static string SoundDescription(uint ssrc) => string.Join("\r\n",
        $"m=audio 9 UDP/TLS/RTP/SAVPF {SoundPayloadType}",
        "c=IN IP4 0.0.0.0",
        "a=mid:sound",
        "a=sendonly",
        "a=rtcp-mux",
        $"a=rtpmap:{SoundPayloadType} opus/{SoundRelay.SampleRate}/2",
        $"a=fmtp:{SoundPayloadType} minptime=10;useinbandfec=1;stereo=1;sprop-stereo=1",
        $"a=ssrc:{ssrc} cname:duoview",
        $"a=ssrc:{ssrc} msid:duoview-sound sound",
        "a=msid:duoview-sound sound",
        "");

    public async Task<string> CreateOfferAsync()
    {
        Rtc.Check(Rtc.rtcSetLocalDescription(_peer, "offer"));
        await _gathered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        return Rtc.LocalDescription(_peer);
    }

    public void AcceptAnswer(string sdp) => Rtc.Check(Rtc.rtcSetRemoteDescription(_peer, sdp, "answer"));

    public unsafe void SendFrame(ReadOnlySpan<byte> data, TimeSpan time)
    {
        if (!Rtc.rtcIsOpen(_track)) return;
        Rtc.rtcSetTrackRtpTimestamp(_track, (uint)(ulong)(time.TotalSeconds * ClockRate));
        fixed (byte* start = data) Rtc.rtcSendMessage(_track, start, data.Length);
    }

    public unsafe void SendSound(ReadOnlySpan<byte> data, TimeSpan time)
    {
        if (!Rtc.rtcIsOpen(_sound)) return;
        Rtc.rtcSetTrackRtpTimestamp(_sound, (uint)(ulong)(time.TotalSeconds * SoundRelay.SampleRate));
        fixed (byte* start = data) Rtc.rtcSendMessage(_sound, start, data.Length);
    }

    public void SendCursor(CursorPosition cursor) =>
        SendText(_cursor, $"[{++_cursorSequence},{cursor.X},{cursor.Y},{cursor.Shape}]");

    public bool SendControl(string json) => SendText(_channel, json);

    private static unsafe bool SendText(int channel, string text)
    {
        if (!Rtc.rtcIsOpen(channel)) return false;
        var bytes = Encoding.UTF8.GetBytes(text + '\0');
        fixed (byte* start = bytes) return Rtc.rtcSendMessage(channel, start, -1) >= 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnState(int peer, int state, nint _)
    {
        if (ByHandle.TryGetValue(peer, out var viewer))
            ThreadPool.QueueUserWorkItem(_ => viewer.StateChanged?.Invoke((Rtc.PeerState)state));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnGathering(int peer, int state, nint _)
    {
        if (state == Rtc.GatheringComplete && ByHandle.TryGetValue(peer, out var viewer))
            viewer._gathered.TrySetResult();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnKeyframeRequest(int track, nint _)
    {
        if (ByHandle.TryGetValue(track, out var viewer)) viewer.KeyframeRequested?.Invoke();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static unsafe void OnMessage(int channel, byte* message, int size, nint _)
    {
        if (size < 0 && ByHandle.TryGetValue(channel, out var viewer)
            && Marshal.PtrToStringUTF8((nint)message) is { } text) viewer.MessageReceived?.Invoke(text);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        ByHandle.TryRemove(_peer, out var _);
        ByHandle.TryRemove(_track, out var _);
        ByHandle.TryRemove(_channel, out var _);
        Rtc.rtcDeletePeerConnection(_peer);
        Marshal.FreeCoTaskMem(_name);
    }
}
