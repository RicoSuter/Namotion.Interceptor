namespace Namotion.Devices.UniFi.Client.Errors;

/// <summary>
/// The console presented a key other than the trusted one.
/// </summary>
public sealed class UniFiCertificateException : UniFiException
{
    internal UniFiCertificateException(string presentedPublicKeyPin, string fingerprint, Exception? innerException = null)
        : base("The UniFi console presented a certificate other than the trusted one. Check it and trust the new key by setting PublicKeyPin.", innerException)
    {
        PresentedPublicKeyPin = presentedPublicKeyPin;
        Fingerprint = fingerprint;
    }

    public string PresentedPublicKeyPin { get; }

    public string Fingerprint { get; }
}
