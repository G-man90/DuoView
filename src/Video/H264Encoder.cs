using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;
using ResultCode = Vortice.MediaFoundation.ResultCode;

namespace DuoView.Video;

/// <summary>
/// Low-latency H.264 through Media Foundation, which exposes Quick Sync, NVENC
/// and AMF the same way. Falls back to the Windows software encoder.
/// </summary>
internal sealed class H264Encoder : IDisposable
{
    private const uint Synchronous = 0x1, Hardware = 0x4, SortAndFilter = 0x40;
    private const uint ConstantBitRate = 0;
    private const uint ConstrainedBaseline = 256;
    private const uint Bt709 = 1, LimitedRange = 2, Progressive = 2;

    private readonly IMFTransform _transform;
    private readonly IMFMediaEventGenerator? _events;
    private readonly IMFDXGIDeviceManager? _deviceManager;
    private readonly CodecSettings _settings;
    private readonly ID3D11Texture2D? _readback;
    private readonly ID3D11Device _device;
    private readonly int _width, _height;
    private int _fps;
    private byte[] _output = new byte[256 * 1024];

    public string Name { get; }
    public bool IsHardware => _events is not null;

    static H264Encoder() => MediaFactory.MFStartup(true).CheckError();

    public static H264Encoder Create(ID3D11Device device, int width, int height, int fps, int bitrate, bool software)
    {
        Exception? failure = null;
        foreach (var hardware in software ? new[] { false } : [true, false])
        {
            var output = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = VideoFormatGuids.H264 };
            using var found = MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder,
                (hardware ? Hardware : Synchronous) | SortAndFilter, null, output);
            foreach (var candidate in found)
            {
                try
                {
                    return new H264Encoder(candidate, hardware, device, width, height, fps, bitrate);
                }
                catch (Exception ex) when (ex is SharpGenException or COMException)
                {
                    failure = ex;
                }
            }
        }
        throw new InvalidOperationException("No working H.264 encoder was found.", failure);
    }

    private H264Encoder(
        IMFActivate activate, bool hardware, ID3D11Device device, int width, int height, int fps, int bitrate)
    {
        (_device, _width, _height, _fps) = (device, width, height, fps);
        Name = activate.GetString(TransformAttributeKeys.MftFriendlyNameAttribute);
        _transform = activate.ActivateObject<IMFTransform>();
        _settings = new CodecSettings(_transform);
        try
        {
            if (hardware)
            {
                _transform.Attributes.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
                _events = _transform.QueryInterface<IMFMediaEventGenerator>();
                _deviceManager = MediaFactory.MFCreateDXGIDeviceManager();
                _deviceManager.ResetDevice(device).CheckError();
                _transform.ProcessMessage(TMessageType.MessageSetD3DManager, (nuint)_deviceManager.NativePointer);
            }
            else
            {
                _readback = device.CreateTexture2D(new Texture2DDescription(
                    Vortice.DXGI.Format.NV12, (uint)width, (uint)height, 1, 1, BindFlags.None,
                    ResourceUsage.Staging, CpuAccessFlags.Read));
            }

            Start(bitrate);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>
    /// Restarts in place, which takes about one frame and makes the next one a keyframe.
    /// Quick Sync accepts a new bitrate while running but ignores it.
    /// </summary>
    public void Reconfigure(int fps, int bitrate)
    {
        _transform.ProcessMessage(TMessageType.MessageNotifyEndOfStream, 0);
        _transform.ProcessMessage(TMessageType.MessageCommandDrain, 0);
        WaitFor(MediaEventTypes.TransformDrainComplete);
        _transform.ProcessMessage(TMessageType.MessageNotifyEndStreaming, 0);
        _transform.SetInputType(0, null, 0);
        _transform.SetOutputType(0, null, 0);
        _fps = fps;
        Start(bitrate);
    }

    private void Start(int bitrate)
    {
        _settings.Set(CodecSettings.RateControlMode, ConstantBitRate);
        _settings.Set(CodecSettings.LowLatency, true);
        _settings.Set(CodecSettings.BFrames, 0u);
        _settings.Set(CodecSettings.GopSize, uint.MaxValue);
        _settings.Set(CodecSettings.MeanBitRate, (uint)bitrate);
        _settings.Set(CodecSettings.MaxBitRate, (uint)bitrate);
        _settings.Set(CodecSettings.BufferSize, (uint)(bitrate / 4));

        using var output = NewType(VideoFormatGuids.H264);
        output.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)bitrate);
        output.Set(MediaTypeAttributeKeys.Mpeg2Profile, ConstrainedBaseline);
        _transform.SetOutputType(0, output, 0);

        using var input = NewType(VideoFormatGuids.NV12);
        _transform.SetInputType(0, input, 0);

        _settings.Set(CodecSettings.LowLatency, true);
        _settings.Set(CodecSettings.GopSize, uint.MaxValue);
        _transform.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, 0);
        _transform.ProcessMessage(TMessageType.MessageNotifyStartOfStream, 0);
    }

    private IMFMediaType NewType(Guid format)
    {
        var type = MediaFactory.MFCreateMediaType();
        type.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
        type.Set(MediaTypeAttributeKeys.Subtype, format);
        type.Set(MediaTypeAttributeKeys.FrameSize, Pack(_width, _height));
        type.Set(MediaTypeAttributeKeys.FrameRate, Pack(_fps, 1));
        type.Set(MediaTypeAttributeKeys.PixelAspectRatio, Pack(1, 1));
        type.Set(MediaTypeAttributeKeys.InterlaceMode, Progressive);
        type.Set(MediaTypeAttributeKeys.VideoPrimaries, 2u);
        type.Set(MediaTypeAttributeKeys.TransferFunction, 5u);
        type.Set(MediaTypeAttributeKeys.YuvMatrix, Bt709);
        type.Set(MediaTypeAttributeKeys.VideoNominalRange, LimitedRange);
        return type;
    }

    private static ulong Pack(int high, int low) => ((ulong)(uint)high << 32) | (uint)low;

    /// <summary>Encodes one frame and returns Annex B data, valid until the next call.</summary>
    public ReadOnlySpan<byte> Encode(ID3D11Texture2D frame, TimeSpan time, bool keyframe)
    {
        if (keyframe) _settings.Set(CodecSettings.ForceKeyFrame, 1u);

        using var buffer = IsHardware ? WrapTexture(frame) : CopyToMemory(frame);
        using var sample = MediaFactory.MFCreateSample();
        sample.AddBuffer(buffer);
        sample.SampleTime = time.Ticks;
        sample.SampleDuration = TimeSpan.TicksPerSecond / _fps;

        WaitFor(MediaEventTypes.TransformNeedInput);
        _transform.ProcessInput(0, sample, 0);
        while (true)
        {
            WaitFor(MediaEventTypes.TransformHaveOutput);
            if (TryReadOutput(out var length)) return _output.AsSpan(0, length);

            using var format = _transform.GetOutputAvailableType(0, 0);
            _transform.SetOutputType(0, format, 0);
        }
    }

    private void WaitFor(MediaEventTypes wanted)
    {
        if (_events is null) return;
        while (true)
        {
            using var next = _events.GetEvent(0);
            next.Status.CheckError();
            if (next.EventType == wanted) return;
        }
    }

    /// <summary>Returns false when the encoder first wants its output format confirmed.</summary>
    private bool TryReadOutput(out int length)
    {
        length = 0;
        var info = _transform.GetOutputStreamInfo(0);
        var providesSamples = (info.Flags & (int)(OutputStreamInfoFlags.OutputStreamProvidesSamples
                                                  | OutputStreamInfoFlags.OutputStreamCanProvideSamples)) != 0;

        var data = new OutputDataBuffer { StreamID = 0 };
        if (!providesSamples)
        {
            data.Sample = MediaFactory.MFCreateSample();
            using var memory = MediaFactory.MFCreateMemoryBuffer(Math.Max(info.Size, _width * _height));
            data.Sample.AddBuffer(memory);
        }

        try
        {
            var result = _transform.ProcessOutput(ProcessOutputFlags.None, 1, ref data, out _);
            if (result == ResultCode.TransformNeedMoreInput) return true;
            if (result == ResultCode.TransformStreamChange) return false;
            result.CheckError();

            using var buffer = data.Sample.ConvertToContiguousBuffer();
            buffer.Lock(out var source, out _, out length);
            try
            {
                if (_output.Length < length) _output = new byte[length * 2];
                Marshal.Copy(source, _output, 0, length);
            }
            finally
            {
                buffer.Unlock();
            }
            return true;
        }
        finally
        {
            data.Events?.Dispose();
            data.Sample?.Dispose();
        }
    }

    private IMFMediaBuffer WrapTexture(ID3D11Texture2D frame)
    {
        var buffer = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, frame, 0, false);
        buffer.CurrentLength = _width * _height * 3 / 2;
        return buffer;
    }

    private unsafe IMFMediaBuffer CopyToMemory(ID3D11Texture2D frame)
    {
        var size = _width * _height * 3 / 2;
        var context = _device.ImmediateContext;
        context.CopyResource(_readback!, frame);
        var mapped = context.Map(_readback!, 0, MapMode.Read);
        try
        {
            var buffer = MediaFactory.MFCreateMemoryBuffer(size);
            buffer.Lock(out var target, out _, out _);
            for (var row = 0; row < _height * 3 / 2; row++)
            {
                Buffer.MemoryCopy((byte*)mapped.DataPointer + row * mapped.RowPitch,
                    (byte*)target + row * _width, _width, _width);
            }
            buffer.Unlock();
            buffer.CurrentLength = size;
            return buffer;
        }
        finally
        {
            context.Unmap(_readback!, 0);
        }
    }

    public void Dispose()
    {
        _settings.Dispose();
        _events?.Dispose();
        MediaFactory.MFShutdownObject(_transform);
        _transform.Dispose();
        _deviceManager?.Dispose();
        _readback?.Dispose();
    }
}
