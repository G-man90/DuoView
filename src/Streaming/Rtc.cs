using System.Runtime.InteropServices;
using System.Text;

namespace DuoView.Streaming;

/// <summary>The parts of the libdatachannel C API that DuoView uses.</summary>
internal static unsafe partial class Rtc
{
    private const string Library = "datachannel";

    public enum PeerState { New, Connecting, Connected, Disconnected, Failed, Closed }

    public const int GatheringComplete = 2;
    public const int AnyStartCode = 3;

    [StructLayout(LayoutKind.Sequential)]
    public struct Configuration
    {
        public nint IceServers;
        public int IceServersCount;
        public nint ProxyServer, BindAddress;
        public int CertificateType;
        public nint CertificateFile, KeyFile, KeyPassword;
        public int TransportPolicy;
        public byte EnableIceTcp, EnableIceUdpMux, DisableAutoNegotiation, ForceMediaTransport;
        public ushort PortRangeBegin, PortRangeEnd;
        public int Mtu, MaxMessageSize;
        public byte DisableFingerprintVerification;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PacketizerInit
    {
        public uint Ssrc;
        public nint Cname;
        public byte PayloadType;
        public uint ClockRate;
        public ushort SequenceNumber;
        public uint Timestamp;
        public ushort MaxFragmentSize;
        public int NalSeparator, ObuPacketization;
        public byte PlayoutDelayId;
        public ushort PlayoutDelayMin, PlayoutDelayMax;
        public byte ColorSpaceId, ColorChromaSitingHorz, ColorChromaSitingVert, ColorRange;
        public byte ColorPrimaries, ColorTransfer, ColorMatrix;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ChannelInit
    {
        public byte Unordered, Unreliable;
        public uint MaxPacketLifeTime, MaxRetransmits;
        public nint Protocol;
        public byte Negotiated, ManualStream;
        public ushort Stream;
    }

    public static int Check(int result) =>
        result >= 0 ? result : throw new InvalidOperationException($"WebRTC call failed (code {result}).");

    public static string LocalDescription(int peer)
    {
        var buffer = new byte[Check(rtcGetLocalDescription(peer, null, 0))];
        fixed (byte* target = buffer) Check(rtcGetLocalDescription(peer, target, buffer.Length));
        return Encoding.UTF8.GetString(buffer).TrimEnd('\0');
    }

    [LibraryImport(Library)]
    public static partial int rtcCreatePeerConnection(in Configuration config);

    [LibraryImport(Library)]
    public static partial int rtcDeletePeerConnection(int peer);

    [LibraryImport(Library)]
    public static partial int rtcSetStateChangeCallback(
        int peer, delegate* unmanaged[Cdecl]<int, int, nint, void> callback);

    [LibraryImport(Library)]
    public static partial int rtcSetGatheringStateChangeCallback(
        int peer, delegate* unmanaged[Cdecl]<int, int, nint, void> callback);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int rtcSetLocalDescription(int peer, string type);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int rtcSetRemoteDescription(int peer, string sdp, string type);

    [LibraryImport(Library)]
    private static partial int rtcGetLocalDescription(int peer, byte* buffer, int size);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int rtcCreateDataChannel(int peer, string label);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int rtcCreateDataChannelEx(int peer, string label, in ChannelInit init);

    [LibraryImport(Library, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int rtcAddTrack(int peer, string description);

    [LibraryImport(Library)]
    public static partial int rtcSetH264Packetizer(int track, in PacketizerInit init);

    [LibraryImport(Library)]
    public static partial int rtcSetOpusPacketizer(int track, in PacketizerInit init);

    [LibraryImport(Library)]
    public static partial int rtcChainRtcpSrReporter(int track);

    [LibraryImport(Library)]
    public static partial int rtcChainRtcpNackResponder(int track, uint maxStoredPackets);

    [LibraryImport(Library)]
    public static partial int rtcChainPliHandler(int track, delegate* unmanaged[Cdecl]<int, nint, void> callback);

    [LibraryImport(Library)]
    public static partial int rtcSetTrackRtpTimestamp(int track, uint timestamp);

    /// <summary>The size is negative when the message is text ending in a zero byte.</summary>
    [LibraryImport(Library)]
    public static partial int rtcSetMessageCallback(
        int id, delegate* unmanaged[Cdecl]<int, byte*, int, nint, void> callback);

    [LibraryImport(Library)]
    public static partial int rtcSendMessage(int id, byte* data, int size);

    [LibraryImport(Library)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static partial bool rtcIsOpen(int id);
}
