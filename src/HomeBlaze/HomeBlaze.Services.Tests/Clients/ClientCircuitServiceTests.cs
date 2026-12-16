using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.Clients;
using HomeBlaze.Services.Tests.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.Tests.Clients;

public class ClientCircuitServiceTests
{
    [Fact]
    public void WhenACircuitConnectsAndDisconnects_ThenTheSnapshotAndChangedFollow()
    {
        // Arrange
        var service = CreateService();
        var changes = 0;
        service.Changed += () => changes++;

        // Act
        var circuit = service.Connect(null, ClientRequestDetails.None, new NoCallbacks());
        var connected = service.Circuits;
        service.Disconnect(circuit);

        // Assert
        Assert.Equal(circuit, Assert.Single(connected));
        Assert.Equal(12, circuit.CircuitId.Length);
        Assert.Empty(service.Circuits);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void WhenACircuitConnectsWithRequestDetails_ThenTheConnectionReportsThem()
    {
        // Act
        var circuit = CreateService().Connect(null, ClientRequestDetails.Create(System.Net.IPAddress.Parse("192.168.1.10"), "Mozilla/5.0"), new NoCallbacks());

        // Assert
        Assert.Equal("192.168.1.10", circuit.RequestDetails.IpAddress);
        Assert.Equal("Mozilla/5.0", circuit.RequestDetails.UserAgent);
    }

    [Fact]
    public void WhenIdsAreCreated_ThenTheyAreLowercaseBase32AndDistinct()
    {
        // Act
        var first = ClientCircuitService.CreateClientId();
        var second = ClientCircuitService.CreateClientId();

        // Assert
        Assert.Matches("^[a-z2-7]{12}$", first);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void WhenACircuitConnectsWithAToken_ThenItKeepsTheHashOfTheTokenAndNotTheToken()
    {
        // Arrange
        var service = CreateService();
        var token = ClientCircuitService.CreateClientToken();

        // Act
        var circuit = service.Connect(token, ClientRequestDetails.None, new NoCallbacks());

        // Assert
        Assert.Equal(ClientCircuitService.HashClientToken(token), circuit.CookieTokenHash);
        Assert.NotEqual(token, circuit.CookieTokenHash);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void WhenACircuitConnectsWithoutAToken_ThenItHasNoTokenHash(string? token)
    {
        // Act
        var circuit = CreateService().Connect(token, ClientRequestDetails.None, new NoCallbacks());

        // Assert
        Assert.Null(circuit.CookieTokenHash);
    }

    [Fact]
    public void WhenTokensAreCreated_ThenTheyAre43Base64UrlCharactersAndDistinct()
    {
        // Act
        var first = ClientCircuitService.CreateClientToken();
        var second = ClientCircuitService.CreateClientToken();

        // Assert
        Assert.Matches("^[A-Za-z0-9_-]{43}$", first);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", second);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void WhenATokenIsHashed_ThenTheHashIsDeterministicLowercaseHexOf64Characters()
    {
        // Act
        var first = ClientCircuitService.HashClientToken("token");
        var second = ClientCircuitService.HashClientToken("token");
        var other = ClientCircuitService.HashClientToken("other");

        // Assert
        Assert.Matches("^[0-9a-f]{64}$", first);
        Assert.Equal(first, second);
        Assert.NotEqual(first, other);
        Assert.Equal("3c469e9d6c5875d37a43f353d4f88e61fcf812c66eee3457465a40b0da4153e0", first);
    }

    [Fact]
    public void WhenACircuitIsAssigned_ThenItReportsTheClient()
    {
        // Arrange
        var circuit = CreateService().Connect(null, ClientRequestDetails.None, new NoCallbacks());

        // Act
        circuit.Assign("abc", "Kitchen");

        // Assert
        Assert.Equal("abc", circuit.ClientId);
        Assert.Equal("Kitchen", circuit.ClientName);
    }

    [Fact]
    public void WhenNoRenameMemberResolverIsSet_ThenThereIsNoRenameMember()
    {
        // Arrange
        var service = CreateService();
        var circuit = service.Connect(null, ClientRequestDetails.None, new NoCallbacks());

        // Act
        var member = service.TryGetRenameMember(circuit);

        // Assert
        Assert.Null(member);
    }

    [Fact]
    public void WhenARenameMemberResolverIsSetAndDisposed_ThenItResolvesOnlyWhileSet()
    {
        // Arrange
        var service = CreateService();
        var circuit = service.Connect(null, ClientRequestDetails.None, new NoCallbacks());
        var subject = new SecretConfigTestSubject(InterceptorSubjectContext.Create().WithRegistry());
        var renameMember = subject.TryGetRegisteredSubject()!.TryGetProperty(nameof(SecretConfigTestSubject.PublicConfig))!;
        ClientCircuit? resolved = null;
        var registration = service.SetRenameMemberResolver(resolvedCircuit =>
        {
            resolved = resolvedCircuit;
            return renameMember;
        });

        // Act
        var memberWhileSet = service.TryGetRenameMember(circuit);
        registration.Dispose();
        var memberAfterDispose = service.TryGetRenameMember(circuit);

        // Assert
        Assert.Same(renameMember, memberWhileSet);
        Assert.Same(circuit, resolved);
        Assert.Null(memberAfterDispose);
    }

    [Fact]
    public void WhenAChangedSubscriberThrows_ThenConnectAndDisconnectCompleteAndTheOtherSubscribersRun()
    {
        // Arrange
        var service = CreateService();
        var changes = 0;
        service.Changed += () => throw new InvalidOperationException("The subscriber failed.");
        service.Changed += () => changes++;

        // Act
        var circuit = service.Connect(null, ClientRequestDetails.None, new NoCallbacks());
        var connected = service.Circuits;
        service.Disconnect(circuit);

        // Assert
        Assert.Equal(circuit, Assert.Single(connected));
        Assert.Empty(service.Circuits);
        Assert.Equal(2, changes);
    }

    private static ClientCircuitService CreateService() =>
        new(TimeProvider.System, NullLogger<ClientCircuitService>.Instance);

    private sealed class NoCallbacks : IClientCircuitCallbacks
    {
        public Task ShowNotificationAsync(Notification notification, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoreClientTokenAsync(string token) => Task.CompletedTask;
    }
}
