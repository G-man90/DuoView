using System.Collections.Concurrent;
using System.Formats.Asn1;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DuoView.Storage;

namespace DuoView.Network;

/// <summary>
/// HTTPS certificates for whichever address the iPad opens, signed by a root made on
/// this computer. The iPad's owner can choose to trust the root. It is limited to
/// private network addresses, so it can never vouch for a real website.
/// </summary>
internal sealed class SiteCertificates : IDisposable
{
    private const string RootFile = "root.bin";

    private static readonly (string Address, string Mask)[] PrivateNetworks =
    [
        ("10.0.0.0", "255.0.0.0"),
        ("172.16.0.0", "255.240.0.0"),
        ("192.168.0.0", "255.255.0.0"),
        ("169.254.0.0", "255.255.0.0")
    ];

    private readonly X509Certificate2 _root = LoadRoot();
    private readonly ConcurrentDictionary<IPAddress, Lazy<X509Certificate2>> _sites = new();

    /// <summary>The public half of the root, safe to hand out.</summary>
    public byte[] PublicRoot => _root.Export(X509ContentType.Cert);

    public X509Certificate2 For(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return _sites.GetOrAdd(address, a => new Lazy<X509Certificate2>(() => CreateSite(a))).Value;
    }

    private static X509Certificate2 LoadRoot()
    {
        if (AppFolder.ReadSecret(RootFile) is { } saved)
        {
            var root = Open(saved);
            if (root.NotAfter > DateTime.Now.AddYears(1)) return root;
            root.Dispose();
        }
        var created = CreateRoot();
        AppFolder.WriteSecret(RootFile, created);
        return Open(created);
    }

    private static byte[] CreateRoot()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=DuoView", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        request.CertificateExtensions.Add(PrivateNetworksOnly());
        using var root = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        return root.Export(X509ContentType.Pfx);
    }

    /// <summary>Name types left out of this list would be unlimited, so host names are listed too.</summary>
    private static X509Extension PrivateNetworksOnly()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        {
            using (writer.PushSequence())
                writer.WriteCharacterString(UniversalTagNumber.IA5String, "duoview.local",
                    new Asn1Tag(TagClass.ContextSpecific, 2));
            foreach (var (address, mask) in PrivateNetworks)
                using (writer.PushSequence())
                    writer.WriteOctetString(
                        [.. IPAddress.Parse(address).GetAddressBytes(), .. IPAddress.Parse(mask).GetAddressBytes()],
                        new Asn1Tag(TagClass.ContextSpecific, 7));
        }
        return new X509Extension("2.5.29.30", writer.Encode(), true);
    }

    private X509Certificate2 CreateSite(IPAddress address)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=DuoView laptop", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(address);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        request.CertificateExtensions.Add(
            X509AuthorityKeyIdentifierExtension.CreateFromCertificate(_root, true, false));

        using var site = request.Create(_root, DateTimeOffset.UtcNow.AddHours(-12),
            DateTimeOffset.UtcNow.AddDays(300), RandomNumberGenerator.GetBytes(16));
        using var complete = site.CopyWithPrivateKey(key);
        return Open(complete.Export(X509ContentType.Pfx));
    }

    private static X509Certificate2 Open(byte[] pfx) =>
        X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);

    public void Dispose()
    {
        foreach (var site in _sites.Values) site.Value.Dispose();
        _root.Dispose();
    }
}
