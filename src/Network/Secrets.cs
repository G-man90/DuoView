using System.Security.Cryptography;

namespace DuoView.Network;

internal static class Secrets
{
    private const string ReadableAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string Ssid() => "DIRECT-DV-" + RandomNumberGenerator.GetString(ReadableAlphabet, 4);

    public static string Passphrase() => RandomNumberGenerator.GetString(ReadableAlphabet, 12);

    public static string AccessKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
}
