using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DuoView.Display;

/// <summary>
/// Parsec VDD 0.45. The driver unplugs its monitors about a second after the
/// last ping, which is what cleans up if this process is killed.
/// </summary>
internal sealed class ParsecDriver : IVirtualDisplayDriver
{
    private const string MonitorId = @"MONITOR\PSCCDD0";
    private const uint IoctlAdd = 0x0022E004;
    private const uint IoctlRemove = 0x0022A008;
    private const uint IoctlPing = 0x0022A00C;
    private static readonly Guid InterfaceId = new("00b41627-04c4-429e-a26e-0265cf50c8fa");
    private static readonly TimeSpan PingInterval = TimeSpan.FromMilliseconds(100);
    private const int PingsPerCheck = 20;
    private static readonly TimeSpan PlugTimeout = TimeSpan.FromSeconds(8);

    public string Name => "Parsec VDD";

    public bool IsInstalled => FindInterface() is not null;

    public IVirtualMonitor AddMonitor()
    {
        var path = FindInterface()
            ?? throw new InvalidOperationException("The virtual display driver is not installed.");

        // Pings keep every Parsec monitor alive, so let one orphaned by a
        // previous crash expire before we start pinging.
        WaitFor(() => Monitors().Count == 0, PlugTimeout);

        return new Monitor(path);
    }

    private static List<string> Monitors() => DisplaySettings.FindMonitors(MonitorId);

    private static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline) return false;
            Thread.Sleep(50);
        }
        return true;
    }

    private static string? FindInterface()
    {
        var id = InterfaceId;
        if (CM_Get_Device_Interface_List_SizeW(out var length, ref id, null, 0) != 0 || length <= 1)
            return null;

        var buffer = new char[length];
        if (CM_Get_Device_Interface_ListW(ref id, null, buffer, length, 0) != 0) return null;

        return new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
    }

    private sealed class Monitor : IVirtualMonitor
    {
        // Separate handles, so a slow add or remove cannot hold up the pings.
        private readonly SafeFileHandle _commands;
        private readonly SafeFileHandle _pings;
        private readonly ManualResetEventSlim _stop = new();
        private readonly Thread _pinger;
        private readonly List<string> _others;
        private readonly int _index = -1;
        private volatile bool _plugged;
        private int _disposed;

        /// <summary>Looked up each time, because Windows can rename a monitor after it arrives.</summary>
        public string? DeviceName => Monitors().Except(_others).FirstOrDefault();

        public event Action? Lost;

        public Monitor(string path)
        {
            _commands = Open(path);
            _pings = Open(path);
            _pinger = new Thread(Ping)
            {
                IsBackground = true,
                Name = "Display keep-alive",
                Priority = ThreadPriority.Highest
            };

            _others = Monitors();
            _pinger.Start();

            try
            {
                _index = Add();
                if (_index < 0) throw new InvalidOperationException("The driver refused to add a monitor.");

                if (!WaitFor(() => DeviceName is not null, PlugTimeout))
                    throw new TimeoutException("Windows did not detect the virtual monitor.");
                _plugged = true;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        /// <summary>The driver refuses new monitors for a moment after removing one.</summary>
        private int Add()
        {
            var deadline = Environment.TickCount64 + (long)PlugTimeout.TotalMilliseconds;
            while (true)
            {
                try
                {
                    return Send(_commands, IoctlAdd, [], returnsValue: true);
                }
                catch (Win32Exception) when (Environment.TickCount64 < deadline)
                {
                    Thread.Sleep(200);
                }
            }
        }

        private void Ping()
        {
            try
            {
                var missing = 0;
                for (var count = 1; ; count++)
                {
                    Send(_pings, IoctlPing, [], returnsValue: false);
                    if (_stop.Wait(PingInterval)) return;

                    if (count % PingsPerCheck != 0 || !_plugged) continue;
                    missing = DeviceName is not null ? 0 : missing + 1;
                    if (missing < 2) continue;
                    Lost?.Invoke();
                    return;
                }
            }
            catch (Win32Exception)
            {
                if (!_stop.IsSet) Lost?.Invoke();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

            try
            {
                if (_index >= 0)
                    Send(_commands, IoctlRemove, [(byte)(_index >> 8), (byte)_index], returnsValue: false);
            }
            catch (Win32Exception)
            {
                // The driver drops the monitor by itself once the pings stop.
            }

            _stop.Set();
            if (Thread.CurrentThread != _pinger) _pinger.Join(TimeSpan.FromSeconds(1));
            _commands.Dispose();
            _pings.Dispose();
        }

        private static SafeFileHandle Open(string path)
        {
            const uint readWrite = 0xC0000000;
            const uint shareReadWrite = 3;
            const uint openExisting = 3;

            var handle = CreateFileW(path, readWrite, shareReadWrite, 0, openExisting, 0, 0);
            return handle.IsInvalid ? throw new Win32Exception() : handle;
        }

        private static int Send(SafeFileHandle device, uint code, ReadOnlySpan<byte> data, bool returnsValue)
        {
            var input = new byte[32];
            data.CopyTo(input);
            var output = new byte[4];

            if (!DeviceIoControl(device, code, input, input.Length, output, output.Length, out _, 0))
                throw new Win32Exception();

            return returnsValue ? BitConverter.ToInt32(output) : 0;
        }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_List_SizeW(
        out int length, ref Guid interfaceClass, string? deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_Interface_ListW(
        ref Guid interfaceClass, string? deviceId, [Out] char[] buffer, int length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device, uint code, byte[] input, int inputSize,
        [Out] byte[] output, int outputSize, out int returned, nint overlapped);
}
