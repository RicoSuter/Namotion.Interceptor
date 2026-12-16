using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Installation.Tests.Testing;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Parent;
using Xunit;

namespace HomeBlaze.Installation.Tests;

public class HomeBlazeInstallationCircuitTests : InstallationClientTestBase
{
    private static readonly ClientRequestDetails KitchenRequest = ClientRequestDetails.Create(System.Net.IPAddress.Parse("192.168.1.10"), "Mozilla/5.0 (X11; Linux x86_64) Firefox/140.0");

    [Fact]
    public void WhenAnAnonymousTabConnectsAndCloses_ThenItsCircuitComesAndGoesAndNoClientIsCreated()
    {
        // Arrange
        var openCircuit = CircuitService.Connect(null, KitchenRequest, new FakeClientCallbacks());

        // Act
        Installation.ReconcileClients();
        var clientCountWhileOpen = Installation.Clients.Count;
        var circuit = Assert.Single(Installation.Circuits).Value;
        var parentCountWhileOpen = circuit.GetParents().Length;
        CircuitService.Disconnect(openCircuit);
        Installation.ReconcileClients();

        // Assert
        Assert.Equal(0, clientCountWhileOpen);
        Assert.Equal(openCircuit.CircuitId, circuit.Id);
        Assert.Equal("192.168.1.10", circuit.IpAddress);
        Assert.Equal(KitchenRequest.UserAgent, circuit.UserAgent);
        Assert.Equal(openCircuit.ConnectedAt, circuit.ConnectedAt);
        Assert.Null(circuit.Client);
        Assert.Null(circuit.ClientPath);
        Assert.StartsWith("Anonymous (", circuit.Title);
        Assert.Equal("Success", circuit.IconColor);
        Assert.Equal(openCircuit.CircuitId, openCircuit.ClientId);
        Assert.Equal(string.Empty, openCircuit.ClientName);
        Assert.Equal(1, parentCountWhileOpen);
        Assert.Empty(Installation.Circuits);
        Assert.Empty(Installation.Clients);
        Assert.Empty(circuit.GetParents());
        Assert.Equal(0, Installation.ConnectedCircuitCount);
    }

    [Fact]
    public async Task WhenAnAnonymousTabIsNamed_ThenANamedClientWithItsCircuitIsCreatedAndPersisted()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        await StartAndWaitUntilRunningAsync();
        try
        {
            var openCircuit = CircuitService.Connect(null, KitchenRequest, callbacks);
            var nameMember = CircuitService.TryGetRenameMember(openCircuit);

            // Act
            await Installation.Circuits[openCircuit.CircuitId].RenameAsync("  Kitchen tablet ", CancellationToken.None);

            // Assert
            Assert.Same(Installation.Circuits[openCircuit.CircuitId].TryGetMethodMember(nameof(HomeBlazeCircuit.RenameAsync)), nameMember);
            var client = Assert.Single(Installation.Clients).Value;
            Assert.Same(client, Installation.Clients[openCircuit.CircuitId]);
            Assert.Equal("Kitchen tablet", client.Name);
            Assert.Equal("Kitchen tablet", client.Title);
            Assert.Equal(openCircuit.CircuitId, client.Id);
            var circuit = Installation.Circuits[openCircuit.CircuitId];
            Assert.Same(circuit, client.Circuits[openCircuit.CircuitId]);
            Assert.Same(client, circuit.Client);
            Assert.True(client.IsConnected);
            Assert.Equal(1, client.CircuitCount);
            Assert.Equal($"Kitchen tablet ({openCircuit.CircuitId[..4]}…)", circuit.Title);
            Assert.Equal("Kitchen tablet", openCircuit.ClientName);
            Assert.Equal(client.TokenHash, openCircuit.CookieTokenHash);
            Assert.Contains(Installation, Root.Written);
            var token = await WaitForStoredTokenAsync(callbacks);
            Assert.NotEqual(client.Id, token);
            Assert.Equal(client.TokenHash, ClientCircuitService.HashClientToken(token));
        }
        finally
        {
            await Installation.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenAnAnonymousTabIsNamed_ThenItsTokenIsStoredAfterTheClientsLockIsReleased()
    {
        // Arrange
        bool? isLockHeldWhileStoring = null;
        var callbacks = new FakeClientCallbacks { OnStoringToken = () => isLockHeldWhileStoring = Installation.IsClientsLockHeldByCurrentThread };

        // Act
        await ConnectNamedAsync("Hall", callbacks);

        // Assert
        await WaitForStoredTokenAsync(callbacks);
        Assert.False(isLockHeldWhileStoring);
    }

    [Fact]
    public async Task WhenANamedClientIsRenamed_ThenItsCircuitTitleFollows()
    {
        // Arrange
        var (openCircuit, client) = await ConnectNamedAsync("Hall");

        // Act
        await client.RenameAsync("Kitchen", CancellationToken.None);

        // Assert
        Assert.Equal($"Kitchen ({openCircuit.CircuitId[..4]}…)", Installation.Circuits[openCircuit.CircuitId].Title);
        Assert.Equal("Kitchen", openCircuit.ClientName);
    }

    [Fact]
    public async Task WhenANamedClientHasTwoTabs_ThenBothCircuitsAreListedUnderTheInstallationAndTheClient()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var (first, client) = await ConnectNamedAsync("Hall", callbacks);
        var token = await WaitForStoredTokenAsync(callbacks);

        // Act
        var second = CircuitService.Connect(token, ClientRequestDetails.Create(System.Net.IPAddress.Parse("192.168.1.20"), "Phone"), new FakeClientCallbacks());
        Installation.ReconcileClients();

        // Assert
        Assert.Same(client, Assert.Single(Installation.Clients).Value);
        Assert.Equal(2, Installation.Circuits.Count);
        Assert.Equal(2, client.CircuitCount);
        Assert.Same(Installation.Circuits[first.CircuitId], client.Circuits[first.CircuitId]);
        Assert.Same(Installation.Circuits[second.CircuitId], client.Circuits[second.CircuitId]);
        Assert.Same(client, client.Circuits[second.CircuitId].Client);
        Assert.Equal("192.168.1.20", client.Circuits[second.CircuitId].IpAddress);
        Assert.Equal(client.Id, second.ClientId);
        Assert.Equal(2, Installation.ConnectedCircuitCount);
    }

    [Fact]
    public async Task WhenATabOfANamedClientCloses_ThenItsCircuitLeavesBothListsAndIsDetached()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var (first, client) = await ConnectNamedAsync("Hall", callbacks);
        var second = CircuitService.Connect(await WaitForStoredTokenAsync(callbacks), KitchenRequest, new FakeClientCallbacks());
        Installation.ReconcileClients();
        var closed = Installation.Circuits[second.CircuitId];
        var parentCountWhileOpen = closed.GetParents().Length;

        // Act
        CircuitService.Disconnect(second);
        Installation.ReconcileClients();

        // Assert
        Assert.Equal(2, parentCountWhileOpen);
        Assert.False(Installation.Circuits.ContainsKey(second.CircuitId));
        Assert.False(client.Circuits.ContainsKey(second.CircuitId));
        Assert.Empty(closed.GetParents());
        Assert.Equal(1, client.CircuitCount);
        Assert.True(client.IsConnected);
        Assert.Same(Installation.Circuits[first.CircuitId], Assert.Single(client.Circuits).Value);
    }

    [Fact]
    public async Task WhenTheLastTabOfANamedClientCloses_ThenTheClientStaysOfflineWithoutCircuits()
    {
        // Arrange
        var (openCircuit, client) = await ConnectNamedAsync("Hall");
        var circuit = client.Circuits[openCircuit.CircuitId];

        // Act
        CircuitService.Disconnect(openCircuit);
        Installation.ReconcileClients();

        // Assert
        Assert.Same(client, Assert.Single(Installation.Clients).Value);
        Assert.Empty(client.Circuits);
        Assert.False(client.IsConnected);
        Assert.Null(client.IconColor);
        Assert.Empty(Installation.Circuits);
        Assert.Empty(circuit.GetParents());
    }

    [Fact]
    public async Task WhenTheSameAnonymousTabIsNamedTwiceConcurrently_ThenOneClientWithOneTokenExists()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var openCircuit = CircuitService.Connect(null, KitchenRequest, callbacks);
        Installation.ReconcileClients();

        // Act
        await Task.WhenAll(
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => NameAsync(openCircuit, "Hall")),
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => NameAsync(openCircuit, "Kitchen")));

        // Assert
        var client = Assert.Single(Installation.Clients).Value;
        Assert.Contains(client.Name, new[] { "Hall", "Kitchen" });
        Assert.Equal(client.Name, openCircuit.ClientName);
        Assert.NotNull(client.TokenHash);
        Assert.Equal(client.TokenHash, openCircuit.CookieTokenHash);
        Assert.Same(Installation.Circuits[openCircuit.CircuitId], Assert.Single(client.Circuits).Value);
        Assert.Equal(client.TokenHash, ClientCircuitService.HashClientToken(await WaitForStoredTokenAsync(callbacks)));
    }

    [Fact]
    public async Task WhenATabOfAForgottenClientClosesLater_ThenItsCircuitIsDetached()
    {
        // Arrange
        var (openCircuit, client) = await ConnectNamedAsync("Hall");
        var circuit = Installation.Circuits[openCircuit.CircuitId];
        await client.ForgetAsync(CancellationToken.None);
        var parentCountAfterForget = circuit.GetParents().Length;

        // Act
        CircuitService.Disconnect(openCircuit);
        Installation.ReconcileClients();

        // Assert
        Assert.Equal(1, parentCountAfterForget);
        Assert.Empty(Installation.Circuits);
        Assert.Empty(circuit.GetParents());
    }

    [Fact]
    public void WhenACircuitClosed_ThenCheckingWhetherItIsPartOfTheInstallationThrows()
    {
        // Arrange
        var openCircuit = CircuitService.Connect(null, KitchenRequest, new FakeClientCallbacks());
        Installation.ReconcileClients();
        var circuit = Installation.Circuits[openCircuit.CircuitId];
        Installation.ThrowIfNotPartOfInstallation(circuit);
        CircuitService.Disconnect(openCircuit);
        Installation.ReconcileClients();

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => Installation.ThrowIfNotPartOfInstallation(circuit));
        Assert.Equal($"The circuit '{circuit.Title}' is not part of the installation.", exception.Message);
    }

    [Fact]
    public async Task WhenNamingATabThatIsNotOpen_ThenItThrows()
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Installation.NameCircuitAsync("unknown12345", "Hall", CancellationToken.None));
        Assert.Equal("This browser tab is not open.", exception.Message);
        Assert.Empty(Installation.Clients);
    }

    [Fact]
    public async Task WhenTheContextResolvesPaths_ThenTheCircuitOfANamedClientLinksToItsClient()
    {
        // Arrange
        Context.AddService<ISubjectPathResolver>(new SubjectPathResolver(Context, () => Root));
        var openCircuit = CircuitService.Connect(null, KitchenRequest, new FakeClientCallbacks());
        Installation.ReconcileClients();
        var circuit = Installation.Circuits[openCircuit.CircuitId];
        var pathWhileAnonymous = circuit.ClientPath;

        // Act
        await NameAsync(openCircuit, "Hall");

        // Assert
        Assert.Null(pathWhileAnonymous);
        Assert.Equal($"/Installation/Clients[{openCircuit.CircuitId}]", circuit.ClientPath);
    }

    [Fact]
    public async Task WhenRunning_ThenACircuitIsReflectedWithoutReconcilingByHand()
    {
        // Arrange
        await StartAndWaitUntilRunningAsync();
        try
        {
            // Act
            CircuitService.Connect(null, KitchenRequest, new FakeClientCallbacks());

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => Installation.ConnectedCircuitCount == 1 && Installation.Circuits.Count == 1,
                message: "The circuit was not reflected");
            Assert.Single(Installation.Circuits);
            Assert.Empty(Installation.Clients);
        }
        finally
        {
            await Installation.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenNotifyingACircuit_ThenOnlyItsTabShowsIt()
    {
        // Arrange
        var firstCallbacks = new FakeClientCallbacks();
        await ConnectNamedAsync("Hall", firstCallbacks);
        var secondCallbacks = new FakeClientCallbacks();
        var second = CircuitService.Connect(await WaitForStoredTokenAsync(firstCallbacks), KitchenRequest, secondCallbacks);
        Installation.ReconcileClients();

        // Act
        await Installation.Circuits[second.CircuitId].SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.Equal("Hello", Assert.Single(secondCallbacks.Notifications).Message);
        Assert.Empty(firstCallbacks.Notifications);
    }

    [Fact]
    public async Task WhenNotifyingAnAnonymousCircuit_ThenItsTabShowsIt()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var openCircuit = CircuitService.Connect(null, KitchenRequest, callbacks);
        Installation.ReconcileClients();

        // Act
        await Installation.Circuits[openCircuit.CircuitId].SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.Equal("Hello", Assert.Single(callbacks.Notifications).Message);
    }

    [Fact]
    public async Task WhenNotifyingAClosedCircuit_ThenTheSendFails()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var openCircuit = CircuitService.Connect(null, KitchenRequest, callbacks);
        Installation.ReconcileClients();
        var circuit = Installation.Circuits[openCircuit.CircuitId];
        CircuitService.Disconnect(openCircuit);
        Installation.ReconcileClients();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => circuit.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None));
        Assert.Empty(callbacks.Notifications);
    }

    [Fact]
    public async Task WhenNotifyingACircuitWhoseTabClosedBeforeAReconcile_ThenTheSendFails()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var openCircuit = CircuitService.Connect(null, KitchenRequest, callbacks);
        Installation.ReconcileClients();
        var circuit = Installation.Circuits[openCircuit.CircuitId];
        CircuitService.Disconnect(openCircuit);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => circuit.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None));
        Assert.Same(circuit, Installation.Circuits[openCircuit.CircuitId]);
        Assert.Equal($"The circuit '{circuit.Title}' is not connected.", exception.Message);
        Assert.Empty(callbacks.Notifications);
    }

    [Fact]
    public async Task WhenAnAnonymousCircuitIsNamed_ThenItsTabJoinsANewNamedClient()
    {
        // Arrange
        var openCircuit = CircuitService.Connect(null, KitchenRequest, new FakeClientCallbacks());
        Installation.ReconcileClients();
        var circuit = Installation.Circuits[openCircuit.CircuitId];

        // Act
        await circuit.RenameAsync("  Kitchen tablet ", CancellationToken.None);

        // Assert
        var client = Assert.Single(Installation.Clients).Value;
        Assert.Equal("Kitchen tablet", client.Name);
        Assert.Same(client, circuit.Client);
        Assert.Same(circuit, client.Circuits[openCircuit.CircuitId]);
    }

    [Fact]
    public async Task WhenACircuitOfANamedClientIsNamed_ThenTheClientIsRenamed()
    {
        // Arrange
        var (openCircuit, client) = await ConnectNamedAsync("Hall");
        var circuit = Installation.Circuits[openCircuit.CircuitId];

        // Act
        await circuit.RenameAsync("Kitchen", CancellationToken.None);

        // Assert
        Assert.Same(client, Assert.Single(Installation.Clients).Value);
        Assert.Equal("Kitchen", client.Name);
        Assert.Equal("Kitchen", openCircuit.ClientName);
    }
}
