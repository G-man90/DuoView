using QRCoder;

namespace DuoView.Network;

internal static class QrRenderer
{
    /// <summary>PNG bytes for a QR code. PngByteQRCode avoids any System.Drawing dependency.</summary>
    public static byte[] Png(string payload, int pixelsPerModule = 8)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(pixelsPerModule);
    }

    /// <summary>
    /// The standard Wi-Fi provisioning payload understood by the stock Android
    /// and iOS camera apps — this is what lets a phone join with no app installed.
    /// </summary>
    public static string WifiPayload(string ssid, string passphrase) =>
        $"WIFI:T:WPA;S:{Escape(ssid)};P:{Escape(passphrase)};H:false;;";

    private static string Escape(string value)
    {
        var sb = new System.Text.StringBuilder(value.Length + 4);
        foreach (var c in value)
        {
            if (c is '\\' or ';' or ',' or ':' or '"') sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }
}
