using System.Security.Cryptography;
using System.Text;
using DuoView.Storage;

namespace DuoView.Network;

internal static class Secrets
{
    private const string ReadableAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const string HotspotFile = "hotspot.bin";

    /// <summary>The hotspot's name and password stay the same, so the iPad rejoins it by itself.</summary>
    public static (string Ssid, string Passphrase) Hotspot()
    {
        if (AppFolder.ReadSecret(HotspotFile) is { } saved
            && Encoding.UTF8.GetString(saved).Split('\n') is [var ssid, var passphrase]) return (ssid, passphrase);

        ssid = "DIRECT-DV-" + RandomNumberGenerator.GetString(ReadableAlphabet, 4);
        passphrase = RandomNumberGenerator.GetString(ReadableAlphabet, 12);
        AppFolder.WriteSecret(HotspotFile, Encoding.UTF8.GetBytes($"{ssid}\n{passphrase}"));
        return (ssid, passphrase);
    }

    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
}
