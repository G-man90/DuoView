using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DuoView.Storage;

namespace DuoView.Network;

/// <summary>
/// Decides which devices may connect. The code on the laptop screen works once and
/// gives the device a key of its own. The laptop keeps only a hash of each key.
/// </summary>
internal sealed class Pairing
{
    private const string DevicesFile = "devices.bin";
    private const int MaxDevices = 20;

    private readonly Lock _gate = new();
    private readonly List<Device> _devices;
    private string _code = Secrets.NewKey();

    private sealed record Device(byte[] KeyHash, DateTime PairedAt);

    public string Code { get { lock (_gate) return _code; } }

    public bool HasDevices { get { lock (_gate) return _devices.Count > 0; } }

    public event Action? Changed;

    public Pairing()
    {
        try
        {
            _devices = AppFolder.ReadSecret(DevicesFile) is { } saved
                ? JsonSerializer.Deserialize<List<Device>>(saved) ?? []
                : [];
        }
        catch (JsonException)
        {
            _devices = [];
        }
    }

    /// <summary>Returns a new device's key, or null if the code is wrong or already used.</summary>
    public string? Pair(string code)
    {
        var key = Secrets.NewKey();
        lock (_gate)
        {
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes(_code)))
                return null;
            _code = Secrets.NewKey();
            if (_devices.Count == MaxDevices) _devices.RemoveAt(0);
            _devices.Add(new Device(Hash(key), DateTime.UtcNow));
            Save();
        }
        Changed?.Invoke();
        return key;
    }

    public bool IsPaired(string key)
    {
        var hash = Hash(key);
        lock (_gate) return _devices.Any(device => CryptographicOperations.FixedTimeEquals(device.KeyHash, hash));
    }

    /// <summary>Makes a code that was shown earlier useless.</summary>
    public void ReplaceCode()
    {
        lock (_gate) _code = Secrets.NewKey();
    }

    public void ForgetAll()
    {
        lock (_gate)
        {
            _devices.Clear();
            Save();
        }
        Changed?.Invoke();
    }

    private void Save() => AppFolder.WriteSecret(DevicesFile, JsonSerializer.SerializeToUtf8Bytes(_devices));

    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
