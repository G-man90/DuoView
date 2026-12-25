using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DuoView.Video;

/// <summary>Copies the newest image of one monitor to a GPU texture. The mouse cursor is not included.</summary>
internal sealed class ScreenCapture : IDisposable
{
    private readonly IDXGIOutputDuplication _duplication;

    public ID3D11Device Device { get; }
    public ID3D11Texture2D Image { get; }
    public int Width { get; }
    public int Height { get; }

    public ScreenCapture(string deviceName)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        var (adapter, output) = Find(factory, deviceName);
        using (adapter)
        using (output)
        {
            D3D11.D3D11CreateDevice(adapter, DriverType.Unknown,
                DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport,
                [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0], out var device).CheckError();
            Device = device!;
            try
            {
                using var threading = Device.QueryInterface<ID3D11Multithread>();
                threading.SetMultithreadProtected(true);

                using var output1 = output.QueryInterface<IDXGIOutput1>();
                _duplication = output1.DuplicateOutput(Device);

                var mode = _duplication.Description.ModeDescription;
                Width = (int)mode.Width;
                Height = (int)mode.Height;
                Image = Device.CreateTexture2D(new Texture2DDescription(
                    mode.Format, mode.Width, mode.Height, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
            }
            catch
            {
                _duplication?.Dispose();
                Device.Dispose();
                throw;
            }
        }
    }

    /// <summary>Updates <see cref="Image"/>. Returns false if the picture did not change in time.</summary>
    public bool TryCapture(int timeoutMs)
    {
        var result = _duplication.AcquireNextFrame((uint)timeoutMs, out var info, out var resource);
        if (result == Vortice.DXGI.ResultCode.WaitTimeout) return false;
        result.CheckError();

        try
        {
            if (info.LastPresentTime == 0) return false;
            using var texture = resource.QueryInterface<ID3D11Texture2D>();
            Device.ImmediateContext.CopyResource(Image, texture);
            return true;
        }
        finally
        {
            resource.Dispose();
            _duplication.ReleaseFrame();
        }
    }

    private static (IDXGIAdapter1, IDXGIOutput) Find(IDXGIFactory1 factory, string deviceName)
    {
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            for (uint j = 0; adapter.EnumOutputs(j, out var output).Success; j++)
            {
                if (output.Description.DeviceName == deviceName) return (adapter, output);
                output.Dispose();
            }
            adapter.Dispose();
        }
        throw new InvalidOperationException($"{deviceName} is not available for capture.");
    }

    public void Dispose()
    {
        _duplication.Dispose();
        Image.Dispose();
        Device.Dispose();
    }
}
