using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Client;
using Namotion.Interceptor.OpcUa.Server;
using Namotion.Interceptor.OpcUa.Tests.Integration.Testing;
using Namotion.Interceptor.OpcUa.Tests.Server;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Opc.Ua;
using Opc.Ua.Client;
using Opc.Ua.Configuration;
using Opc.Ua.Server;
using ISession = Opc.Ua.Client.ISession;

namespace Namotion.Interceptor.OpcUa.Tests.Integration;

/// <summary>
/// Which users the server accepts, asked by a session of the SDK's own client.
/// </summary>
[Trait("Category", "Integration")]
public class OpcUaServerUserAuthenticationTests
{
    [Fact]
    public async Task WhenTheApplicationAuthenticatesUsers_ThenOnlyItsUsersConnectWithTheirRoles()
    {
        // Arrange
        using var certificate = CreateUserCertificate();
        using var otherCertificate = CreateUserCertificate();
        using var expiredCertificate = CreateUserCertificate(validFromInDays: -20);
        using var futureCertificate = CreateUserCertificate(validFromInDays: 10);
        await using var test = await UserTest.StartAsync(UserAuthenticationExample.CreateConfiguration(
            certificate.Thumbprint, expiredCertificate.Thumbprint, futureCertificate.Thumbprint));

        // Act & Assert
        await AssertRefusedAsync(test, new UserIdentity());
        await AssertRefusedAsync(test, new UserIdentity("operator", "wrong"u8));
        await AssertRefusedAsync(test, new UserIdentity("operator", ""u8));
        await AssertRefusedAsync(test, new UserIdentity("somebody", "password"u8));
        await AssertRefusedAsync(test, new UserIdentity(otherCertificate));
        await AssertRefusedAsync(test, new UserIdentity(expiredCertificate));
        await AssertRefusedAsync(test, new UserIdentity(futureCertificate));

        await using (await test.ConnectAsync(new UserIdentity("operator", "password"u8)))
        {
            AssertSession(test, "operator", ObjectIds.WellKnownRole_Operator);
        }

        await using (await test.ConnectAsync(new UserIdentity(certificate)))
        {
            AssertSession(test, certificate.Subject, ObjectIds.WellKnownRole_Engineer);
        }
    }

    [Fact]
    public async Task WhenTheApplicationAcceptsAnonymousUsers_ThenTheyConnect()
    {
        // Arrange
        await using var test = await UserTest.StartAsync(new RecordingUserConfiguration(
            token => token is AnonymousIdentityToken ? new UserIdentity(token) { GrantedRoleIds = { ObjectIds.WellKnownRole_Observer } } : null));

        // Act
        await using var session = await test.ConnectAsync(new UserIdentity(), MessageSecurityMode.None);

        // Assert
        AssertSession(test, "Anonymous", ObjectIds.WellKnownRole_Observer);
        await AssertRefusedAsync(test, new UserIdentity("operator", "password"u8));
    }

    [Fact]
    public async Task WhenTheApplicationDoesNotAuthenticateUsers_ThenEveryUserConnects()
    {
        // Arrange
        await using var test = await UserTest.StartAsync(new UnprotectedCertificateConfiguration());
        using var certificate = CreateUserCertificate();

        // Act & Assert
        IUserIdentity[] identities =
        [
            new UserIdentity(),
            new UserIdentity("made up", ""u8),
            new UserIdentity(certificate),
            new UserIdentity(new X509IdentityToken { CertificateData = certificate.RawData }),
            new UserIdentity(new X509IdentityToken { CertificateData = certificate.RawData, PolicyId = await test.GetPolicyIdAsync(UserTokenType.Anonymous) })
        ];
        foreach (var identity in identities)
        {
            await using var session = await test.ConnectAsync(identity);
            AssertSession(test, identity.DisplayName);
        }
    }

    [Theory]
    [InlineData(UserTokenType.Anonymous, SecurityPolicies.Basic256Sha256)]
    [InlineData(UserTokenType.Certificate, SecurityPolicies.None)]
    public async Task WhenAClientDoesNotProveThatItOwnsTheCertificate_ThenItIsRefused(UserTokenType policyType, string certificatePolicyUri)
    {
        // Arrange
        using var certificate = CreateUserCertificate();
        var configuration = CreateAcceptingConfiguration(certificatePolicyUri);
        await using var test = await UserTest.StartAsync(configuration);
        var token = new X509IdentityToken { CertificateData = certificate.RawData, PolicyId = await test.GetPolicyIdAsync(policyType) };

        // Act & Assert
        await AssertRefusedAsync(test, new UserIdentity(token));
        await AssertRefusedAsync(test, new UserIdentity(token), MessageSecurityMode.None);
        Assert.Empty(configuration.Tokens);
    }

    [Theory]
    [InlineData(null, MessageSecurityMode.SignAndEncrypt)]
    [InlineData("", MessageSecurityMode.SignAndEncrypt)]
    [InlineData(null, MessageSecurityMode.None)]
    [InlineData("", MessageSecurityMode.None)]
    [InlineData(SecurityPolicies.Basic256Sha256, MessageSecurityMode.None)]
    public async Task WhenTheSignatureOfACertificateIsRequired_ThenOnlyItsOwnerConnects(string? certificatePolicyUri, MessageSecurityMode securityMode)
    {
        // Arrange
        using var certificate = CreateUserCertificate();
        using var otherCertificate = CreateUserCertificate();
        var configuration = CreateAcceptingConfiguration(certificatePolicyUri);
        await using var test = await UserTest.StartAsync(configuration);

        // Act & Assert: the SDK refuses a wrong signature before it asks for the user.
        await AssertRefusedAsync(test, new UserIdentity(new ForgedToken(certificate, otherCertificate)), securityMode);
        await AssertRefusedAsync(test, new UserIdentity(new ForgedToken(certificate, null)), securityMode, StatusCodes.BadIdentityTokenInvalid);
        Assert.Empty(configuration.Tokens);

        await using var session = await test.ConnectAsync(new UserIdentity(certificate), securityMode);
        Assert.Single(configuration.Tokens);
    }

    [Fact]
    public async Task WhenTheCallbackThrows_ThenTheUserIsRefusedAndOthersStillConnect()
    {
        // Arrange
        await using var test = await UserTest.StartAsync(new RecordingUserConfiguration(
            token => token is UserNameIdentityToken ? throw new InvalidOperationException("The store is down.") : new UserIdentity(token)));

        // Act & Assert
        await AssertRefusedAsync(test, new UserIdentity("operator", "password"u8));
        Assert.Contains(test.Logger.Entries, entry => entry.Exception?.Message == "The store is down.");
        await using var session = await test.ConnectAsync(new UserIdentity());
    }

    [Fact]
    public async Task WhenAUserConnectsAsSoonAsTheServerRuns_ThenItIsAuthenticated()
    {
        // Arrange
        var configuration = new RecordingUserConfiguration(_ => null);
        await using var test = await UserTest.CreateAsync(configuration);
        var application = await configuration.CreateApplicationInstanceAsync();
        await test.Server.LoadApplicationCertificateAsync(application, CancellationToken.None);
        using var server = new CallbackServer(test.Server, configuration)
        {
            OnStarted = () => Record.ExceptionAsync(() => Task.Run(() => test.ConnectAsync(new UserIdentity()))).GetAwaiter().GetResult()
        };

        // Act
        await application.StartAsync(server);

        // Assert
        await server.StopAsync();
        Assert.Equal(StatusCodes.BadIdentityTokenRejected, Assert.IsType<ServiceResultException>(server.Result).StatusCode);
        Assert.Single(configuration.Tokens);
    }

    [Fact]
    public async Task WhenTheServerRestarts_ThenUsersAreStillAuthenticated()
    {
        // Arrange
        await using var test = await UserTest.StartAsync(UserAuthenticationExample.CreateConfiguration());

        // Act
        await test.RestartAsync();

        // Assert
        await AssertRefusedAsync(test, new UserIdentity("operator", "wrong"u8));
        await using var session = await test.ConnectAsync(new UserIdentity("operator", "password"u8));
        AssertSession(test, "operator", ObjectIds.WellKnownRole_Operator);
    }

    [Fact]
    public async Task WhenTheCallbackIsRemovedWhileTheServerRuns_ThenUsersAreAuthenticatedUntilTheNextStart()
    {
        // Arrange
        var configuration = new RecordingUserConfiguration(_ => null);
        await using var test = await UserTest.StartAsync(configuration);

        // Act & Assert
        configuration.AuthenticateUser = null;
        await AssertRefusedAsync(test, new UserIdentity());

        await test.RestartAsync();
        await using var session = await test.ConnectAsync(new UserIdentity());
        Assert.Single(configuration.Tokens);
    }

    [Fact]
    public async Task WhenAUserNameHasLineBreaks_ThenTheSessionIsLoggedWithoutThem()
    {
        // Arrange
        await using var test = await UserTest.StartAsync(new OpcUaServerConfiguration());

        // Act
        await using (await test.ConnectAsync(new UserIdentity("a\nforged", ""u8)))
        {
        }

        // Assert
        Assert.Contains("a?forged", Assert.Single(test.Logger.Entries, entry => entry.Message.Contains("closing")).Message);
    }

    [Fact]
    public async Task WhenASessionChangesItsUser_ThenTheNewUserIsAuthenticatedAndARefusedOneDoesNotReplaceTheOldOne()
    {
        // Arrange
        await using var test = await UserTest.StartAsync(new RecordingUserConfiguration(token => token switch
        {
            AnonymousIdentityToken => new UserIdentity(token),
            UserNameIdentityToken { UserName: "operator" } => new UserIdentity(token) { GrantedRoleIds = { ObjectIds.WellKnownRole_Operator } },
            _ => null
        }));
        await using var session = await test.ConnectAsync(new UserIdentity());

        // Act & Assert
        await session.Session.UpdateSessionAsync(new UserIdentity("operator", "password"u8), []);
        AssertSession(test, "operator", ObjectIds.WellKnownRole_Operator);

        var exception = await Assert.ThrowsAsync<ServiceResultException>(() => session.Session.UpdateSessionAsync(new UserIdentity("admin", "password"u8), []));
        Assert.Equal(StatusCodes.BadIdentityTokenRejected, exception.StatusCode);
        AssertSession(test, "operator", ObjectIds.WellKnownRole_Operator);
    }

    private static RecordingUserConfiguration CreateAcceptingConfiguration(string? certificatePolicyUri) => new(token => new UserIdentity(token))
    {
        UserTokenPolicies =
        [
            new UserTokenPolicy(UserTokenType.Anonymous) { SecurityPolicyUri = SecurityPolicies.None },
            new UserTokenPolicy(UserTokenType.Certificate) { SecurityPolicyUri = certificatePolicyUri }
        ]
    };

    private static async Task AssertRefusedAsync(
        UserTest test,
        IUserIdentity identity,
        MessageSecurityMode securityMode = MessageSecurityMode.SignAndEncrypt,
        uint expectedStatusCode = StatusCodes.BadIdentityTokenRejected)
    {
        var exception = await Assert.ThrowsAsync<ServiceResultException>(() => test.ConnectAsync(identity, securityMode));
        Assert.Equal(expectedStatusCode, exception.StatusCode);
    }

    private static void AssertSession(UserTest test, string userName, params NodeId[] roles)
    {
        var session = Assert.Single(test.Server.CurrentServer!.CurrentInstance.SessionManager.GetSessions(), session => session.Activated);
        Assert.Equal(userName, session.Identity.DisplayName);
        Assert.Equal(roles, session.EffectiveIdentity.GrantedRoleIds);
    }

    private static X509Certificate2 CreateUserCertificate(int validFromInDays = -5) =>
        CertificateFactory.CreateCertificate("urn:test:user", "User", "CN=User", null)
            .SetNotBefore(DateTime.UtcNow.AddDays(validFromInDays))
            .SetNotAfter(DateTime.UtcNow.AddDays(validFromInDays + 10))
            .CreateForRSA();

    /// <summary>
    /// A certificate signed with the key of another one, or not at all.
    /// </summary>
    private sealed class ForgedToken : X509IdentityToken
    {
        private readonly X509Certificate2? _signingCertificate;

        public ForgedToken(X509Certificate2 certificate, X509Certificate2? signingCertificate)
        {
            CertificateData = certificate.RawData;
            _signingCertificate = signingCertificate;
        }

        public override SignatureData Sign(byte[] dataToSign, string securityPolicyUri, ITelemetryContext telemetry) =>
            _signingCertificate is null ? new SignatureData() : SecurityPolicies.Sign(_signingCertificate, securityPolicyUri, dataToSign);
    }

    /// <summary>
    /// Accepts every user, because it does not authenticate them, with a certificate policy that requires no signature.
    /// </summary>
    private sealed class UnprotectedCertificateConfiguration : OpcUaServerConfiguration
    {
        public override async Task<ApplicationInstance> CreateApplicationInstanceAsync()
        {
            var application = await base.CreateApplicationInstanceAsync();
            application.ApplicationConfiguration.ServerConfiguration.UserTokenPolicies
                .Single(policy => policy.TokenType == UserTokenType.Certificate).SecurityPolicyUri = SecurityPolicies.None;
            return application;
        }
    }

    /// <summary>
    /// Runs a callback once the SDK accepts sessions, which is before its start returns.
    /// </summary>
    private sealed class CallbackServer(OpcUaSubjectServer server, OpcUaServerConfiguration configuration)
        : OpcUaStandardServer(server.RootSubject, server, configuration, NullLogger.Instance)
    {
        public required Func<Exception?> OnStarted { get; init; }

        public Exception? Result { get; private set; }

        protected override void OnServerStarted(IServerInternal server) => Result = OnStarted();
    }

    private sealed record ConnectedSession(ISession Session) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Session.CloseAsync();
            Session.Dispose();
        }
    }

    private sealed class UserTest : IAsyncDisposable
    {
        private readonly PortLease _port;
        private readonly OpcUaClientConfiguration _clientConfiguration;
        private readonly ApplicationConfiguration _client;

        private UserTest(OpcUaServerConfiguration configuration, PortLease port, OpcUaClientConfiguration clientConfiguration, ApplicationConfiguration client)
        {
            _port = port;
            _clientConfiguration = clientConfiguration;
            _client = client;

            configuration.BaseAddress = port.BaseAddress;
            configuration.CertificateStoreBasePath = Path.Combine(port.CertificateStoreBasePath, "server");
            configuration.AutoAcceptUntrustedCertificates = true;

            var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
            Server = new OpcUaSubjectServer(new TestRoot(context), configuration, Logger);
        }

        public RecordingLogger Logger { get; } = new();

        public OpcUaSubjectServer Server { get; }

        public static async Task<UserTest> CreateAsync(OpcUaServerConfiguration configuration)
        {
            var port = await OpcUaTestPortPool.AcquireAsync();
            try
            {
                var clientConfiguration = new OpcUaClientConfiguration
                {
                    ServerUrl = port.ServerUrl,
                    CertificateStoreBasePath = Path.Combine(port.CertificateStoreBasePath, "client"),
                    AutoAcceptUntrustedCertificates = true
                };
                var application = await clientConfiguration.CreateApplicationInstanceAsync();
                await ApplicationCertificateLoader.EnsureLoadedAsync(
                    application, autoCreate: true, CertificateFactory.DefaultLifeTime, clientConfiguration.ResolvedTelemetryContext, NullLogger.Instance, CancellationToken.None);
                return new UserTest(configuration, port, clientConfiguration, application.ApplicationConfiguration);
            }
            catch
            {
                port.Dispose();
                throw;
            }
        }

        public static async Task<UserTest> StartAsync(OpcUaServerConfiguration configuration)
        {
            var test = await CreateAsync(configuration);
            try
            {
                await test.Server.StartAsync(CancellationToken.None);
                await AsyncTestHelpers.WaitUntilAsync(() => test.Server.Diagnostics.IsOperational == true, message: "The server should start.");
                return test;
            }
            catch
            {
                await test.DisposeAsync();
                throw;
            }
        }

        public async Task RestartAsync()
        {
            var previous = Server.CurrentServer;
            await ((IFaultInjectable)Server).InjectFaultAsync(FaultType.Kill, CancellationToken.None);
            await AsyncTestHelpers.WaitUntilAsync(
                () => Server.CurrentServer is { } current && current != previous && Server.Diagnostics.IsOperational == true,
                message: "The server should restart.");
        }

        public async Task<string> GetPolicyIdAsync(UserTokenType type) =>
            (await GetEndpointAsync(MessageSecurityMode.SignAndEncrypt)).UserIdentityTokens.Single(policy => policy.TokenType == type).PolicyId;

        public async Task<ConnectedSession> ConnectAsync(IUserIdentity identity, MessageSecurityMode securityMode = MessageSecurityMode.SignAndEncrypt)
        {
            var endpoint = new ConfiguredEndpoint(null, await GetEndpointAsync(securityMode), EndpointConfiguration.Create(_client));
            return new ConnectedSession(await _clientConfiguration.ActualSessionFactory.CreateAsync(
                _client, endpoint, updateBeforeConnect: false, sessionName: "Test", sessionTimeout: 60_000, identity, preferredLocales: null));
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Server.StopAsync(CancellationToken.None);
                Server.Dispose();
            }
            finally
            {
                _port.Dispose();
            }
        }

        private async Task<EndpointDescription> GetEndpointAsync(MessageSecurityMode securityMode)
        {
            using var discovery = await DiscoveryClient.CreateAsync(_client, new Uri(_port.ServerUrl), EndpointConfiguration.Create(_client));
            return (await discovery.GetEndpointsAsync(null)).First(endpoint => endpoint.SecurityMode == securityMode);
        }
    }
}
