using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Installation.Tests.Testing;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Parent;
using Xunit;

namespace HomeBlaze.Installation.Tests;

public class HomeBlazeInstallationCircuitTests
{
    private static readonly ClientRequestDetails KitchenRequest = new("192.168.1.10", "Mozilla/5.0 (X11; Linux x86_64) Firefox/140.0");

    private readonly ClientCircuitService _circuits = new(TimeProvider.System, NullLogger<ClientCircuitService>.Instance);
    private readonly IInterceptorSubjectContext _context;
    private readonly TestRoot _root;
    private readonly HomeBlazeInstallation _installation;

    public HomeBlazeInstallationCircuitTests()
    {
        _context = SubjectContextFactory.Create(new ServiceCollection());
        _root = new TestRoot(_context);
        _installation = HomeBlazeInstallationTests.CreateInstallation(HomeBlazeInstallationTests.CreateBuild(), clientCircuits: _circuits);
        _root.Installation = _installation;
    }

    [Fact]
    public void WhenAnAnonymousTabConnectsAndCloses_ThenItsCircuitComesAndGoesAndNoClientIsCreated()
    {
        // Arrange
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());

        // Act
        _installation.ReconcileClients();
        var clientCountWhileOpen = _installation.Clients.Count;
        var circuit = Assert.Single(_installation.Circuits).Value;
        var parentCountWhileOpen = circuit.GetParents().Length;
        _circuits.Disconnect(connection);
        _installation.ReconcileClients();

        // Assert
        Assert.Equal(0, clientCountWhileOpen);
        Assert.Equal(connection.CircuitId, circuit.Id);
        Assert.Equal("192.168.1.10", circuit.IpAddress);
        Assert.Equal(KitchenRequest.UserAgent, circuit.UserAgent);
        Assert.Equal(connection.ConnectedAt, circuit.ConnectedAt);
        Assert.Null(circuit.Client);
        Assert.Null(circuit.ClientPath);
        Assert.StartsWith("Anonymous (", circuit.Title);
        Assert.Equal("Success", circuit.IconColor);
        Assert.Equal(connection.CircuitId, connection.ClientId);
        Assert.Equal(string.Empty, connection.ClientName);
        Assert.Equal(1, parentCountWhileOpen);
        Assert.Empty(_installation.Circuits);
        Assert.Empty(_installation.Clients);
        Assert.Empty(circuit.GetParents());
        Assert.Equal(0, _installation.ConnectedCircuitCount);
    }

    [Fact]
    public async Task WhenAnAnonymousTabIsNamed_ThenANamedClientWithItsCircuitIsCreatedAndPersisted()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        await _installation.StartAsync(CancellationToken.None);
        try
        {
            var connection = _circuits.Connect(null, KitchenRequest, callbacks);

            // Act
            await _circuits.RenameAsync(connection, "  Kitchen tablet ", CancellationToken.None);

            // Assert
            var client = Assert.Single(_installation.Clients).Value;
            Assert.Same(client, _installation.Clients[connection.CircuitId]);
            Assert.Equal("Kitchen tablet", client.Name);
            Assert.Equal("Kitchen tablet", client.Title);
            Assert.Equal(connection.CircuitId, client.Id);
            var circuit = _installation.Circuits[connection.CircuitId];
            Assert.Same(circuit, client.Circuits[connection.CircuitId]);
            Assert.Same(client, circuit.Client);
            Assert.True(client.IsConnected);
            Assert.Equal(1, client.CircuitCount);
            Assert.Equal($"Kitchen tablet ({connection.CircuitId[..4]}…)", circuit.Title);
            Assert.Equal("Kitchen tablet", connection.ClientName);
            Assert.Equal(client.TokenHash, connection.CookieTokenHash);
            Assert.Contains(_installation, _root.Written);
            await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
            var token = callbacks.StoredTokens[0];
            Assert.NotEqual(client.Id, token);
            Assert.Equal(client.TokenHash, ClientCircuitService.HashClientToken(token));
        }
        finally
        {
            await _installation.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenANamedClientIsRenamed_ThenItsCircuitTitleFollows()
    {
        // Arrange
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var client = _installation.Clients[connection.CircuitId];

        // Act
        await client.RenameAsync("Kitchen", CancellationToken.None);

        // Assert
        Assert.Equal($"Kitchen ({connection.CircuitId[..4]}…)", _installation.Circuits[connection.CircuitId].Title);
        Assert.Equal("Kitchen", connection.ClientName);
    }

    [Fact]
    public async Task WhenANamedClientHasTwoTabs_ThenBothCircuitsAreListedUnderTheInstallationAndTheClient()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var first = _circuits.Connect(null, KitchenRequest, callbacks);
        _installation.ReconcileClients();
        await NameAsync(first, "Hall");
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");

        // Act
        var second = _circuits.Connect(callbacks.StoredTokens[0], new ClientRequestDetails("192.168.1.20", "Phone"), new FakeClientCallbacks());
        _installation.ReconcileClients();

        // Assert
        var client = Assert.Single(_installation.Clients).Value;
        Assert.Equal(2, _installation.Circuits.Count);
        Assert.Equal(2, client.CircuitCount);
        Assert.Same(_installation.Circuits[first.CircuitId], client.Circuits[first.CircuitId]);
        Assert.Same(_installation.Circuits[second.CircuitId], client.Circuits[second.CircuitId]);
        Assert.Same(client, client.Circuits[second.CircuitId].Client);
        Assert.Equal("192.168.1.20", client.Circuits[second.CircuitId].IpAddress);
        Assert.Equal(client.Id, second.ClientId);
        Assert.Equal(2, _installation.ConnectedCircuitCount);
    }

    [Fact]
    public async Task WhenATabOfANamedClientCloses_ThenItsCircuitLeavesBothListsAndIsDetached()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var first = _circuits.Connect(null, KitchenRequest, callbacks);
        _installation.ReconcileClients();
        await NameAsync(first, "Hall");
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var second = _circuits.Connect(callbacks.StoredTokens[0], KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var client = _installation.Clients[first.CircuitId];
        var closed = _installation.Circuits[second.CircuitId];
        var parentCountWhileOpen = closed.GetParents().Length;

        // Act
        _circuits.Disconnect(second);
        _installation.ReconcileClients();

        // Assert
        Assert.Equal(2, parentCountWhileOpen);
        Assert.False(_installation.Circuits.ContainsKey(second.CircuitId));
        Assert.False(client.Circuits.ContainsKey(second.CircuitId));
        Assert.Empty(closed.GetParents());
        Assert.Equal(1, client.CircuitCount);
        Assert.True(client.IsConnected);
        Assert.Same(_installation.Circuits[first.CircuitId], Assert.Single(client.Circuits).Value);
    }

    [Fact]
    public async Task WhenTheLastTabOfANamedClientCloses_ThenTheClientStaysOfflineWithoutCircuits()
    {
        // Arrange
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var client = _installation.Clients[connection.CircuitId];
        var circuit = client.Circuits[connection.CircuitId];

        // Act
        _circuits.Disconnect(connection);
        _installation.ReconcileClients();

        // Assert
        Assert.Same(client, Assert.Single(_installation.Clients).Value);
        Assert.Empty(client.Circuits);
        Assert.False(client.IsConnected);
        Assert.Null(client.IconColor);
        Assert.Empty(_installation.Circuits);
        Assert.Empty(circuit.GetParents());
    }

    [Fact]
    public async Task WhenTheSameAnonymousTabIsNamedTwiceConcurrently_ThenOneClientWithOneTokenExists()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var connection = _circuits.Connect(null, KitchenRequest, callbacks);
        _installation.ReconcileClients();

        // Act
        await Task.WhenAll(
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => NameAsync(connection, "Hall")),
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => NameAsync(connection, "Kitchen")));

        // Assert
        var client = Assert.Single(_installation.Clients).Value;
        Assert.Contains(client.Name, new[] { "Hall", "Kitchen" });
        Assert.Equal(client.Name, connection.ClientName);
        Assert.NotNull(client.TokenHash);
        Assert.Equal(client.TokenHash, connection.CookieTokenHash);
        Assert.Same(_installation.Circuits[connection.CircuitId], Assert.Single(client.Circuits).Value);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        Assert.Equal(client.TokenHash, ClientCircuitService.HashClientToken(Assert.Single(callbacks.StoredTokens)));
    }

    [Fact]
    public async Task WhenATabOfAForgottenClientClosesLater_ThenItsCircuitIsDetached()
    {
        // Arrange
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var circuit = _installation.Circuits[connection.CircuitId];
        await _installation.Clients[connection.CircuitId].ForgetAsync(CancellationToken.None);
        var parentCountAfterForget = circuit.GetParents().Length;

        // Act
        _circuits.Disconnect(connection);
        _installation.ReconcileClients();

        // Assert
        Assert.Equal(1, parentCountAfterForget);
        Assert.Empty(_installation.Circuits);
        Assert.Empty(circuit.GetParents());
    }

    [Fact]
    public void WhenACircuitClosed_ThenCheckingWhetherItIsPartOfTheInstallationThrows()
    {
        // Arrange
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var circuit = _installation.Circuits[connection.CircuitId];
        _installation.ThrowIfNotPartOfInstallation(circuit);
        _circuits.Disconnect(connection);
        _installation.ReconcileClients();

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => _installation.ThrowIfNotPartOfInstallation(circuit));
        Assert.Equal($"The circuit '{circuit.Title}' is not part of the installation.", exception.Message);
    }

    [Fact]
    public async Task WhenNamingATabThatIsNotOpen_ThenItThrows()
    {
        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _installation.NameCircuitAsync("unknown12345", "Hall", CancellationToken.None));
        Assert.Equal("This browser is not known to the installation yet.", exception.Message);
        Assert.Empty(_installation.Clients);
    }

    [Fact]
    public async Task WhenTheContextResolvesPaths_ThenTheCircuitOfANamedClientLinksToItsClient()
    {
        // Arrange
        _context.AddService<ISubjectPathResolver>(new SubjectPathResolver(_context, () => _root));
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var circuit = _installation.Circuits[connection.CircuitId];
        var pathWhileAnonymous = circuit.ClientPath;

        // Act
        await NameAsync(connection, "Hall");

        // Assert
        Assert.Null(pathWhileAnonymous);
        Assert.Equal($"/Installation/Clients[{connection.CircuitId}]", circuit.ClientPath);
    }

    [Fact]
    public async Task WhenRunning_ThenACircuitIsReflectedWithoutReconcilingByHand()
    {
        // Arrange
        await _installation.StartAsync(CancellationToken.None);
        try
        {
            // Act
            _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => _installation.ConnectedCircuitCount == 1 && _installation.Circuits.Count == 1,
                message: "The circuit was not reflected");
            Assert.Single(_installation.Circuits);
            Assert.Empty(_installation.Clients);
        }
        finally
        {
            await _installation.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task WhenNotifyingACircuit_ThenOnlyItsTabShowsIt()
    {
        // Arrange
        var firstCallbacks = new FakeClientCallbacks();
        var first = _circuits.Connect(null, KitchenRequest, firstCallbacks);
        _installation.ReconcileClients();
        await NameAsync(first, "Hall");
        await AsyncTestHelpers.WaitUntilAsync(() => firstCallbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var secondCallbacks = new FakeClientCallbacks();
        var second = _circuits.Connect(firstCallbacks.StoredTokens[0], KitchenRequest, secondCallbacks);
        _installation.ReconcileClients();

        // Act
        await _installation.Circuits[second.CircuitId].SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.Equal("Hello", Assert.Single(secondCallbacks.Notifications).Message);
        Assert.Empty(firstCallbacks.Notifications);
    }

    [Fact]
    public async Task WhenNotifyingAnAnonymousCircuit_ThenItsTabShowsIt()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var connection = _circuits.Connect(null, KitchenRequest, callbacks);
        _installation.ReconcileClients();

        // Act
        await _installation.Circuits[connection.CircuitId].SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.Equal("Hello", Assert.Single(callbacks.Notifications).Message);
    }

    [Fact]
    public async Task WhenNotifyingAClosedCircuit_ThenTheSendFails()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var connection = _circuits.Connect(null, KitchenRequest, callbacks);
        _installation.ReconcileClients();
        var circuit = _installation.Circuits[connection.CircuitId];
        _circuits.Disconnect(connection);
        _installation.ReconcileClients();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => circuit.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None));
        Assert.Empty(callbacks.Notifications);
    }

    [Fact]
    public async Task WhenAnAnonymousCircuitIsNamed_ThenItsTabJoinsANewNamedClient()
    {
        // Arrange
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var circuit = _installation.Circuits[connection.CircuitId];

        // Act
        await circuit.RenameAsync("  Kitchen tablet ", CancellationToken.None);

        // Assert
        var client = Assert.Single(_installation.Clients).Value;
        Assert.Equal("Kitchen tablet", client.Name);
        Assert.Same(client, circuit.Client);
        Assert.Same(circuit, client.Circuits[connection.CircuitId]);
    }

    [Fact]
    public async Task WhenACircuitOfANamedClientIsNamed_ThenTheClientIsRenamed()
    {
        // Arrange
        var connection = _circuits.Connect(null, KitchenRequest, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var circuit = _installation.Circuits[connection.CircuitId];

        // Act
        await circuit.RenameAsync("Kitchen", CancellationToken.None);

        // Assert
        Assert.Equal("Kitchen", Assert.Single(_installation.Clients).Value.Name);
        Assert.Equal("Kitchen", connection.ClientName);
    }

    private Task NameAsync(ClientCircuit connection, string name) =>
        _installation.NameCircuitAsync(connection.CircuitId, name, CancellationToken.None);
}
