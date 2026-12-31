using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Namotion.Interceptor.OpcUa.Server;
using Opc.Ua;

namespace Namotion.Interceptor.OpcUa.Tests.Server;

/// <summary>
/// The example of the documentation.
/// </summary>
internal static class UserAuthenticationExample
{
    public static OpcUaServerConfiguration CreateConfiguration(params string[] trustedThumbprints)
    {
        return new OpcUaServerConfiguration
        {
            AuthenticateUser = token => token switch
            {
                UserNameIdentityToken user when IsPasswordOf(user.UserName, user.DecryptedPassword) =>
                    new UserIdentity(token) { GrantedRoleIds = { ObjectIds.WellKnownRole_Operator } },
                X509IdentityToken user when IsTrustedUser(user.CertificateData) =>
                    new UserIdentity(token) { GrantedRoleIds = { ObjectIds.WellKnownRole_Engineer } },
                _ => null
            }
        };

        static bool IsPasswordOf(string? userName, byte[]? password) =>
            userName == "operator" && CryptographicOperations.FixedTimeEquals(password, "password"u8);

        bool IsTrustedUser(byte[] certificateData)
        {
            using var certificate = X509CertificateLoader.LoadCertificate(certificateData);
            var now = DateTime.Now; // The validity period is in local time.
            return trustedThumbprints.Contains(certificate.Thumbprint) && certificate.NotBefore <= now && now <= certificate.NotAfter;
        }
    }
}
