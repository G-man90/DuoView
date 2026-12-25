using System.Diagnostics;
using System.Runtime.InteropServices;
using Concentus;
using Concentus.Enums;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DuoView.Audio;

internal delegate void EncodedSoundHandler(ReadOnlySpan<byte> data, TimeSpan time);

/// <summary>
/// Sends what the laptop is playing to the viewer and mutes the laptop meanwhile.
/// Follows the default speakers when headphones are plugged in or out.
/// </summary>
internal sealed class SoundRelay : IDisposable
{
    public const int SampleRate = 48_000;
    private const int Channels = 2, FrameSamples = SampleRate / 100, Bitrate = 128_000;
    private const int PollMs = 5, DeviceCheckMs = 1000;

    private static readonly TimeSpan FrameTime = TimeSpan.FromMilliseconds(10);

    private readonly EncodedSoundHandler _send;
    private readonly Thread _thread;
    private readonly ManualResetEvent _stop = new(false);
    private readonly long _started = Stopwatch.GetTimestamp();

    public SoundRelay(EncodedSoundHandler send)
    {
        _send = send;
        _thread = new Thread(Run) { IsBackground = true, Name = "Sound", Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    private void Run()
    {
        while (!_stop.WaitOne(0))
        {
            try
            {
                using var devices = new MMDeviceEnumerator();
                using var speakers = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                Relay(devices, speakers);
            }
            catch (COMException ex)
            {
                // Expected when the speakers disappear or none are connected.
                Trace.WriteLine($"Sound restarted: {ex.Message}");
                _stop.WaitOne(DeviceCheckMs);
            }
        }
    }

    private void Relay(MMDeviceEnumerator devices, MMDevice speakers)
    {
        const AudioClientStreamFlags flags = AudioClientStreamFlags.Loopback
            | AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
        const long buffer = 1_000_000;

        using var client = speakers.AudioClient;
        client.Initialize(AudioClientShareMode.Shared, flags, buffer, 0,
            WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, Channels), Guid.Empty);
        using var capture = client.AudioCaptureClient;

        OpusCodecFactory.AttemptToUseNativeLibrary = false;
        using var encoder = OpusCodecFactory.CreateEncoder(SampleRate, Channels, OpusApplication.OPUS_APPLICATION_AUDIO);
        encoder.Bitrate = Bitrate;
        encoder.Complexity = 5;

        using var mute = new SpeakerMute(speakers);
        client.Start();

        var pending = new float[FrameSamples * Channels];
        var filled = 0;
        var packet = new byte[1500];
        var time = TimeSpan.Zero;
        var checkedAt = Environment.TickCount64;

        while (!_stop.WaitOne(PollMs))
        {
            mute.Hold();
            while (capture.GetNextPacketSize() > 0)
            {
                var source = capture.GetBuffer(out var frames, out var state);
                var samples = Read(source, frames * Channels, state);
                while (!samples.IsEmpty)
                {
                    var count = Math.Min(samples.Length, pending.Length - filled);
                    samples[..count].CopyTo(pending.AsSpan(filled));
                    samples = samples[count..];
                    if ((filled += count) < pending.Length) continue;
                    filled = 0;

                    // Nothing arrives during silence, so catch up with the clock afterwards.
                    var now = Stopwatch.GetElapsedTime(_started);
                    time = (now - time).Duration() > TimeSpan.FromMilliseconds(200) ? now : time + FrameTime;
                    var length = encoder.Encode(pending, FrameSamples, packet, packet.Length);
                    _send(packet.AsSpan(0, length), time);
                }
                capture.ReleaseBuffer(frames);
            }

            if (Environment.TickCount64 - checkedAt < DeviceCheckMs) continue;
            checkedAt = Environment.TickCount64;
            using var current = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (current.ID != speakers.ID) return;
        }
    }

    private static unsafe ReadOnlySpan<float> Read(nint source, int count, AudioClientBufferFlags state) =>
        state.HasFlag(AudioClientBufferFlags.Silent) ? new float[count] : new ReadOnlySpan<float>((void*)source, count);

    public void Dispose()
    {
        _stop.Set();
        _thread.Join();
        _stop.Dispose();
    }
}
