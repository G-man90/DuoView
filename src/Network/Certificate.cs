using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace DuoView.Network;

/// <summary>
/// The laptop's own HTTPS certificate. It is created on this computer, stored
/// encrypted for this Windows user, and reused so Safari only asks once.
/// </summary>
internal static class Certificate
{
    private static readonly string Store = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DuoView", "https.bin");

    public static X509Certificate2 Load()
    {
        try
        {
            var saved = Open(ProtectedData.Unprotect(File.ReadAllBytes(Store), null, DataProtectionScope.CurrentUser));
            if (saved.NotAfter > DateTime.Now.AddDays(7)) return saved;
            saved.Dispose();
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
        {
        }

        var created = Create();
        Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
        File.WriteAllBytes(Store, ProtectedData.Protect(created, null, DataProtectionScope.CurrentUser));
        return Open(created);
    }

    private static X509Certificate2 Open(byte[] pfx) => X509CertificateLoader.LoadPkcs12(pfx, null);

    private static byte[] Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=DuoView", key, HashAlgorithmName.SHA256);

        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("duoview.local");
        names.AddIpAddress(IPAddress.Parse(NetworkProbe.HotspotAddress));
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));

        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(800));
        return certificate.Export(X509ContentType.Pfx);
    }
}
