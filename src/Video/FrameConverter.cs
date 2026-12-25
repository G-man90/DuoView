using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DuoView.Video;

/// <summary>Converts the captured BGRA image to the NV12 format encoders need, on the GPU.</summary>
internal sealed class FrameConverter : IDisposable
{
    private readonly ID3D11VideoDevice _device;
    private readonly ID3D11VideoContext _context;
    private readonly ID3D11VideoProcessorEnumerator _enumerator;
    private readonly ID3D11VideoProcessor _processor;
    private readonly ID3D11VideoProcessorInputView _input;
    private readonly ID3D11VideoProcessorOutputView _output;

    public ID3D11Texture2D Image { get; }

    public FrameConverter(ScreenCapture capture)
    {
        var (width, height) = ((uint)capture.Width, (uint)capture.Height);
        _device = capture.Device.QueryInterface<ID3D11VideoDevice>();
        _context = capture.Device.ImmediateContext.QueryInterface<ID3D11VideoContext>();

        _enumerator = _device.CreateVideoProcessorEnumerator<ID3D11VideoProcessorEnumerator>(
            new VideoProcessorContentDescription
            {
                InputFrameFormat = VideoFrameFormat.Progressive,
                InputWidth = width,
                InputHeight = height,
                OutputWidth = width,
                OutputHeight = height,
                InputFrameRate = new Rational(60, 1),
                OutputFrameRate = new Rational(60, 1),
                Usage = VideoUsage.OptimalSpeed
            });
        _processor = _device.CreateVideoProcessor(_enumerator, 0);

        Image = capture.Device.CreateTexture2D(new Texture2DDescription(
            Format.NV12, width, height, 1, 1, BindFlags.RenderTarget));

        _input = _device.CreateVideoProcessorInputView(capture.Image, _enumerator,
            new VideoProcessorInputViewDescription { ViewDimension = VideoProcessorInputViewDimension.Texture2D });
        _output = _device.CreateVideoProcessorOutputView(Image, _enumerator,
            new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D });

        _context.VideoProcessorSetStreamFrameFormat(_processor, 0, VideoFrameFormat.Progressive);
        _context.VideoProcessorSetStreamAutoProcessingMode(_processor, 0, false);
        _context.VideoProcessorSetStreamColorSpace(_processor, 0, new VideoProcessorColorSpace());
        _context.VideoProcessorSetOutputColorSpace(_processor, new VideoProcessorColorSpace
        {
            YCbCr_Matrix = 1,
            Nominal_Range = (uint)VideoProcessorNominalRange.Range_16_235
        });
    }

    public void Convert() => _context.VideoProcessorBlt(_processor, _output, 0, 1,
        [new VideoProcessorStream { Enable = true, InputSurface = _input }]).CheckError();

    public void Dispose()
    {
        _output.Dispose();
        _input.Dispose();
        Image.Dispose();
        _processor.Dispose();
        _enumerator.Dispose();
        _context.Dispose();
        _device.Dispose();
    }
}
