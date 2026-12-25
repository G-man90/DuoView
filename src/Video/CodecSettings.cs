using System.Runtime.InteropServices;
using Vortice.MediaFoundation;

namespace DuoView.Video;

/// <summary>Minimal ICodecAPI wrapper, which Vortice does not provide.</summary>
internal sealed unsafe class CodecSettings : IDisposable
{
    public static readonly Guid RateControlMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
    public static readonly Guid MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52");
    public static readonly Guid MaxBitRate = new("9651eae4-39b9-4ebf-85ef-d7f444ec7465");
    public static readonly Guid BufferSize = new("0db96574-b6a4-4c8b-8106-3773de0310cd");
    public static readonly Guid GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
    public static readonly Guid BFrames = new("8d390aac-dc5c-4200-b57f-814d04babab2");
    public static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    public static readonly Guid ForceKeyFrame = new("398c1b98-8353-475a-9ef2-8f265d260345");

    private const int SetValueSlot = 9;
    private const ushort VtBool = 11, VtUint = 19;

    private readonly nint _api;

    public CodecSettings(IMFTransform transform)
    {
        var id = new Guid("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(transform.NativePointer, in id, out _api));
    }

    public bool Set(Guid setting, uint value) => Set(setting, new Variant { Type = VtUint, Value = value });

    public bool Set(Guid setting, bool value) =>
        Set(setting, new Variant { Type = VtBool, Value = value ? 0xFFFFu : 0 });

    private bool Set(Guid setting, Variant value)
    {
        var method = (delegate* unmanaged<nint, Guid*, Variant*, int>)(*(void***)_api)[SetValueSlot];
        return method(_api, &setting, &value) >= 0;
    }

    public void Dispose() => Marshal.Release(_api);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public uint Value;
    }
}
