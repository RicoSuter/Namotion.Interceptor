using Microsoft.Extensions.Logging;
using Moq;
using Namotion.Interceptor.OpcUa.Server;
using Namotion.Interceptor.Testing;
using Opc.Ua;
using Opc.Ua.Server;

namespace Namotion.Interceptor.OpcUa.Tests.Server;

public class OpcUaUserAuthenticatorTests
{
    private const string EndpointPolicyUri = SecurityPolicies.Aes256_Sha256_RsaPss;

    private readonly RecordingLogger _logger = new();

    [Theory]
    [InlineData(UserTokenType.Certificate, SecurityPolicies.Basic256Sha256, SecurityPolicies.None, true)]
    [InlineData(UserTokenType.Certificate, null, EndpointPolicyUri, true)]
    [InlineData(UserTokenType.Certificate, "", EndpointPolicyUri, true)]
    [InlineData(UserTokenType.Certificate, null, SecurityPolicies.None, false)]
    [InlineData(UserTokenType.Certificate, "", SecurityPolicies.None, false)]
    [InlineData(UserTokenType.Certificate, null, null, false)]
    [InlineData(UserTokenType.Certificate, SecurityPolicies.None, EndpointPolicyUri, false)]
    [InlineData(UserTokenType.Anonymous, SecurityPolicies.None, EndpointPolicyUri, false)]
    [InlineData(UserTokenType.Anonymous, SecurityPolicies.Basic256Sha256, EndpointPolicyUri, false)]
    [InlineData(UserTokenType.UserName, SecurityPolicies.None, EndpointPolicyUri, false)]
    [InlineData(UserTokenType.IssuedToken, SecurityPolicies.Basic256Sha256, EndpointPolicyUri, false)]
    public void WhenAClientSendsACertificate_ThenTheApplicationIsAskedOnlyWhenTheSignatureWasChecked(
        UserTokenType policyType, string? policyUri, string? endpointPolicyUri, bool isAccepted)
    {
        // Arrange
        var configuration = new RecordingUserConfiguration(CreateIdentity);
        var args = new ImpersonateEventArgs(
            new X509IdentityToken { CertificateData = [1] },
            new UserTokenPolicy(policyType) { SecurityPolicyUri = policyUri },
            new EndpointDescription { SecurityPolicyUri = endpointPolicyUri });

        // Act
        Authenticate(configuration, args);

        // Assert
        AssertResult(args, isAccepted);
        Assert.Equal(isAccepted ? 1 : 0, configuration.Tokens.Count);
    }

    [Theory]
    [InlineData(typeof(AnonymousIdentityToken), UserTokenType.Anonymous, true)]
    [InlineData(typeof(AnonymousIdentityToken), UserTokenType.UserName, false)]
    [InlineData(typeof(UserNameIdentityToken), UserTokenType.UserName, true)]
    [InlineData(typeof(UserNameIdentityToken), UserTokenType.Anonymous, false)]
    [InlineData(typeof(UserNameIdentityToken), UserTokenType.Certificate, false)]
    [InlineData(typeof(IssuedIdentityToken), UserTokenType.IssuedToken, true)]
    [InlineData(typeof(IssuedIdentityToken), UserTokenType.UserName, false)]
    [InlineData(typeof(UserIdentityToken), UserTokenType.Anonymous, false)]
    public void WhenAClientSendsAToken_ThenTheApplicationIsAskedOnlyWhenItsTypeFitsThePolicy(
        Type tokenType, UserTokenType policyType, bool isAccepted)
    {
        // Arrange
        var configuration = new RecordingUserConfiguration(CreateIdentity);
        var args = CreateArgs((UserIdentityToken)Activator.CreateInstance(tokenType)!, policyType);

        // Act
        Authenticate(configuration, args);

        // Assert
        AssertResult(args, isAccepted);
        Assert.Equal(isAccepted ? 1 : 0, configuration.Tokens.Count);
    }

    [Fact]
    public void WhenTheCallbackReturnsAnIdentity_ThenTheSessionGetsIt()
    {
        // Arrange
        var identity = new UserIdentity();
        var token = new UserNameIdentityToken { UserName = "operator" };
        var configuration = new RecordingUserConfiguration(_ => identity);
        var args = CreateArgs(token, UserTokenType.UserName);

        // Act
        Authenticate(configuration, args);

        // Assert
        Assert.Same(identity, args.Identity);
        Assert.Null(args.IdentityValidationError);
        Assert.Same(token, Assert.Single(configuration.Tokens));
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhenTheCallbackThrows_ThenTheUserIsRefusedAndTheErrorIsLogged(bool isServiceResult)
    {
        // Arrange: a result that is good could otherwise be taken for an accepted user.
        Exception error = isServiceResult ? new ServiceResultException(StatusCodes.Good) : new InvalidOperationException("The store is down.");
        var args = CreateArgs(new UserNameIdentityToken { UserName = "operator" }, UserTokenType.UserName);

        // Act
        Authenticate(new RecordingUserConfiguration(_ => throw error), args);

        // Assert
        AssertResult(args, isAccepted: false);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Same(error, entry.Exception);
        Assert.Contains("operator", entry.Message);
    }

    [Fact]
    public void WhenARefusedUserNameHasControlCharacters_ThenTheyAreNotLogged()
    {
        // Arrange
        var args = CreateArgs(
            new UserNameIdentityToken { UserName = "a\nforged\r\u2028line\u0085\u001b\u202E\u200B\U000E0041" + new string('x', 10_000) },
            UserTokenType.UserName);

        // Act
        Authenticate(new RecordingUserConfiguration(_ => null), args);

        // Assert
        var warning = Assert.Single(_logger.Warnings);
        Assert.Contains("a?forged??line?????xxx", warning);
        Assert.True(warning.Length < 500);
    }

    [Fact]
    public void WhenACertificateIsRefused_ThenItsThumbprintIsLogged()
    {
        // Arrange
        using var certificate = CertificateFactory.CreateCertificate("urn:test:user", "User", "CN=User", null).CreateForRSA();
        var args = CreateArgs(new X509IdentityToken { CertificateData = certificate.RawData }, UserTokenType.Certificate);

        // Act
        Authenticate(new RecordingUserConfiguration(_ => null), args);

        // Assert
        AssertResult(args, isAccepted: false);
        Assert.Contains(certificate.Thumbprint, Assert.Single(_logger.Warnings));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3 })]
    public void WhenARefusedCertificateCannotBeRead_ThenTheRefusalIsStillLogged(byte[]? certificateData)
    {
        // Arrange
        var args = CreateArgs(new X509IdentityToken { CertificateData = certificateData }, UserTokenType.Certificate);

        // Act
        Authenticate(new RecordingUserConfiguration(_ => null), args);

        // Assert
        AssertResult(args, isAccepted: false);
        Assert.Contains("(unreadable certificate)", Assert.Single(_logger.Warnings));
    }

    private static UserIdentity CreateIdentity(UserIdentityToken token) => new();

    private static ImpersonateEventArgs CreateArgs(UserIdentityToken token, UserTokenType policyType) => new(
        token,
        new UserTokenPolicy(policyType) { SecurityPolicyUri = SecurityPolicies.Basic256Sha256 },
        new EndpointDescription { SecurityPolicyUri = EndpointPolicyUri });

    private void Authenticate(OpcUaServerConfiguration configuration, ImpersonateEventArgs args) =>
        new OpcUaUserAuthenticator(configuration.AuthenticateUser!, _logger).OnImpersonateUser(Mock.Of<ISession>(), args);

    private static void AssertResult(ImpersonateEventArgs args, bool isAccepted)
    {
        Assert.Equal(isAccepted, args.Identity is not null);
        Assert.Equal(isAccepted ? null : StatusCodes.BadIdentityTokenRejected, args.IdentityValidationError?.StatusCode.Code);
    }
}
