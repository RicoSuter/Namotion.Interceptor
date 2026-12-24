using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Namotion.Devices.Networking.Tests.Testing;

internal static class TestCertificates
{
    /// <returns>A self-signed certificate with a new key.</returns>
    internal static X509Certificate2 Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=device.local", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pkcs12), null);
    }
}
