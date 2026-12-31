using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging;
using Opc.Ua;
using Opc.Ua.Server;

namespace Namotion.Interceptor.OpcUa.Server;

/// <summary>
/// Asks <see cref="OpcUaServerConfiguration.AuthenticateUser"/> about each user before the SDK accepts it.
/// </summary>
internal sealed class OpcUaUserAuthenticator(Func<UserIdentityToken, IUserIdentity?> authenticateUser, ILogger logger)
{
    private const int MaxLoggedUserNameLength = 256;

    public void OnImpersonateUser(ISession session, ImpersonateEventArgs args)
    {
        // Set until a user is accepted, because the SDK accepts one without an error, even when it has no identity.
        args.IdentityValidationError = new ServiceResult(StatusCodes.BadIdentityTokenRejected);

        try
        {
            if (GetTokenError(args) is { } error)
            {
                LogRefusedUser(LogLevel.Warning, args, error);
            }
            else if (authenticateUser(args.NewIdentity) is { } identity)
            {
                args.Identity = identity;
                args.IdentityValidationError = null;
            }
            else
            {
                LogRefusedUser(LogLevel.Warning, args, "the application does not accept the user");
            }
        }
        catch (Exception exception)
        {
            LogRefusedUser(LogLevel.Error, args, "the application failed to authenticate the user", exception);
        }
    }

    /// <summary>
    /// Returns why the token proves nothing about the user. The client selects the policy of its token, but the SDK neither
    /// compares their types nor checks the signature of a certificate when the policy has no security.
    /// </summary>
    private static string? GetTokenError(ImpersonateEventArgs args)
    {
        var policy = args.UserTokenPolicy;
        UserTokenType? tokenType = args.NewIdentity switch
        {
            AnonymousIdentityToken => UserTokenType.Anonymous,
            UserNameIdentityToken => UserTokenType.UserName,
            X509IdentityToken => UserTokenType.Certificate,
            IssuedIdentityToken => UserTokenType.IssuedToken,
            _ => null
        };

        if (tokenType != policy.TokenType)
        {
            return $"the client selected a policy for {policy.TokenType}";
        }

        // A policy without a URI uses the one of the endpoint.
        var securityPolicyUri = string.IsNullOrEmpty(policy.SecurityPolicyUri)
            ? args.EndpointDescription.SecurityPolicyUri
            : policy.SecurityPolicyUri;

        return tokenType == UserTokenType.Certificate && securityPolicyUri is (null or "" or SecurityPolicies.None)
            ? "the policy for certificates has no security, so nothing proves that the client owns the certificate"
            : null;
    }

    private void LogRefusedUser(LogLevel level, ImpersonateEventArgs args, string reason, Exception? exception = null) =>
        logger.Log(level, exception, "Refused the OPC UA user {User} with the token type {TokenType}, because {Reason}.",
            GetUserText(args.NewIdentity), args.NewIdentity?.GetType().Name, reason);

    private static string? GetUserText(UserIdentityToken? token) => token switch
    {
        UserNameIdentityToken user => ToLogText(user.UserName),
        X509IdentityToken user => GetThumbprint(user.CertificateData),
        _ => null
    };

    private static string GetThumbprint(byte[]? certificateData)
    {
        try
        {
            using var certificate = X509CertificateLoader.LoadCertificate(certificateData ?? []);
            return certificate.Thumbprint;
        }
        catch (CryptographicException)
        {
            return "(unreadable certificate)";
        }
    }

    /// <summary>
    /// Returns a user name without line breaks and other invisible characters. The client chooses the name, which could
    /// otherwise forge lines of the log.
    /// </summary>
    public static string? ToLogText(string? text) => text is null
        ? null
        : string.Concat(text.EnumerateRunes().Take(MaxLoggedUserNameLength).Select(rune => Rune.GetUnicodeCategory(rune)
            is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
            ? new Rune('?')
            : rune));
}
