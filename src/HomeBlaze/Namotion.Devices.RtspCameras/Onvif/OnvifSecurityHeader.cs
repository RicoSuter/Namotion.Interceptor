using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Namotion.Devices.RtspCameras.Onvif;

/// <summary>The login of ONVIF, a UsernameToken of WS-Security that contains a digest and never the password.</summary>
internal static class OnvifSecurityHeader
{
    private const string TokenProfile = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0";
    private const string MessageSecurity = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0";
    private static readonly XNamespace Security = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Utility = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    /// <summary>Creates a login that can be used once. A camera refuses it when <paramref name="created"/> is not about its own time.</summary>
    public static XElement Create(string username, string? password, DateTimeOffset created)
    {
        var nonce = RandomNumberGenerator.GetBytes(16);
        var createdText = created.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        return new XElement(Security + "Security",
            new XElement(Security + "UsernameToken",
                new XElement(Security + "Username", username),
                new XElement(Security + "Password",
                    new XAttribute("Type", $"{TokenProfile}#PasswordDigest"), ComputeDigest(nonce, createdText, password)),
                new XElement(Security + "Nonce", new XAttribute("EncodingType", $"{MessageSecurity}#Base64Binary"), Convert.ToBase64String(nonce)),
                new XElement(Utility + "Created", createdText)));
    }

    internal static string ComputeDigest(byte[] nonce, string created, string? password) =>
#pragma warning disable S4790 // WS-Security prescribes SHA-1 for the digest, and a camera accepts no other
        Convert.ToBase64String(SHA1.HashData([.. nonce, .. Encoding.UTF8.GetBytes(created + password)]));
#pragma warning restore S4790
}
