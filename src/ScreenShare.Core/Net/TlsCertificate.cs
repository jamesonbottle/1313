using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ScreenShare.Core.Net;

// Self-signed server certificate, new on every app run. The phone does not validate the chain;
// trust comes from the pairing code, which is derived from Sha256.
public sealed class TlsCertificate : IDisposable
{
    private TlsCertificate(X509Certificate2 certificate)
    {
        Certificate = certificate;
        Sha256 = SHA256.HashData(certificate.RawData);
    }

    public X509Certificate2 Certificate { get; }

    // SHA-256 of the DER bytes of the certificate.
    public byte[] Sha256 { get; }

    public static TlsCertificate CreateSelfSigned()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=ScreenShare Receiver", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));

        var now = DateTimeOffset.UtcNow;
        using var ephemeral = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(1));

        // Schannel cannot use the ephemeral key from CreateSelfSigned; export to PFX and load it back.
        var certificate = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pfx), null);
        return new TlsCertificate(certificate);
    }

    public void Dispose() => Certificate.Dispose();
}
