using System.Runtime.InteropServices;
using System.Text.Json;

namespace DuoView.Input;

/// <summary>
/// Turns gestures from the viewer into mouse input on one monitor. Each move and
/// click is sent as one batch, so a hand on the real mouse cannot come between them.
/// </summary>
internal sealed class TouchInput(Func<Rectangle?> monitor) : IDisposable
{
    private const uint Move = 0x1, LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10;
    private const uint Wheel = 0x800, HorizontalWheel = 0x1000, VirtualDesk = 0x4000, Absolute = 0x8000;
    private const double WheelPerPixel = 1.2;

    private readonly Lock _gate = new();
    private double _wheelX, _wheelY;
    private bool _pressed, _disposed;

    /// <summary>
    /// Accepts ["move" | "down" | "up" | "click" | "context", x, y] or ["scroll", x, y, dx, dy].
    /// Positions run from 0 to 1 across the monitor and distances are in its pixels.
    /// </summary>
    public void Handle(string message)
    {
        string? kind;
        double[] values;
        try
        {
            using var json = JsonDocument.Parse(message);
            kind = json.RootElement[0].GetString();
            values = json.RootElement.EnumerateArray().Skip(1).Select(v => v.GetDouble()).ToArray();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or IndexOutOfRangeException or FormatException)
        {
            return;
        }
        if (values.Length < 2 || !values.All(double.IsFinite)) return;

        lock (_gate)
        {
            if (_disposed || monitor() is not { } bounds) return;
            var move = MoveTo(bounds, values[0], values[1]);
            switch (kind)
            {
                case "move":
                    Send(move);
                    break;
                case "down" when !_pressed:
                    _pressed = true;
                    Send(move, Button(LeftDown));
                    break;
                case "up" when _pressed:
                    _pressed = false;
                    Send(move, Button(LeftUp));
                    break;
                case "click" when !_pressed:
                    Send(move, Button(LeftDown), Button(LeftUp));
                    break;
                case "context" when !_pressed:
                    Send(move, Button(RightDown), Button(RightUp));
                    break;
                case "scroll" when values.Length == 4:
                    Scroll(move, values[2], values[3]);
                    break;
            }
        }
    }

    private void Scroll(MouseInput move, double x, double y)
    {
        // The page follows the fingers, so horizontal turns the opposite way to the wheel.
        const double limit = 10_000;
        _wheelX -= Math.Clamp(x, -limit, limit) * WheelPerPixel;
        _wheelY += Math.Clamp(y, -limit, limit) * WheelPerPixel;
        var (stepX, stepY) = ((int)_wheelX, (int)_wheelY);
        (_wheelX, _wheelY) = (_wheelX - stepX, _wheelY - stepY);

        var inputs = new List<MouseInput> { move };
        if (stepY != 0) inputs.Add(new MouseInput { Flags = Wheel, Data = stepY });
        if (stepX != 0) inputs.Add(new MouseInput { Flags = HorizontalWheel, Data = stepX });
        Send([.. inputs]);
    }

    private static MouseInput MoveTo(Rectangle monitor, double x, double y)
    {
        var desktop = SystemInformation.VirtualScreen;
        var pixelX = monitor.X + (int)(Math.Clamp(x, 0, 1) * (monitor.Width - 1) + 0.5);
        var pixelY = monitor.Y + (int)(Math.Clamp(y, 0, 1) * (monitor.Height - 1) + 0.5);
        return new MouseInput
        {
            X = ToAbsolute(pixelX - desktop.X, desktop.Width),
            Y = ToAbsolute(pixelY - desktop.Y, desktop.Height),
            Flags = Move | Absolute | VirtualDesk
        };
    }

    /// <summary>Aims at the middle of the pixel, because Windows rounds down when it converts back.</summary>
    private static int ToAbsolute(int pixel, int size) => (int)((pixel + 0.5) * 65536 / size);

    /// <summary>Windows swaps the buttons again for left-handed mice, so undo that first.</summary>
    private static MouseInput Button(uint flag)
    {
        if (SystemInformation.MouseButtonsSwapped)
        {
            flag = flag switch
            {
                LeftDown => RightDown,
                LeftUp => RightUp,
                RightDown => LeftDown,
                _ => LeftUp
            };
        }
        return new MouseInput { Flags = flag };
    }

    private static void Send(params MouseInput[] mouse)
    {
        var inputs = mouse.Select(m => new Input { Mouse = m }).ToArray();
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    /// <summary>Lets go of the button if the viewer left in the middle of a drag.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            if (!_pressed) return;
            _pressed = false;
            Send(Button(LeftUp));
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y, Data;
        public uint Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public int Type;
        public MouseInput Mouse;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}
