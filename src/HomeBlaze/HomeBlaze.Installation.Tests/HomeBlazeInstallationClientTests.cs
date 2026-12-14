using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Installation.Tests.Testing;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Installation.Tests;

public class HomeBlazeInstallationClientTests
{
    private readonly ClientCircuitService _circuits = new(TimeProvider.System, NullLogger<ClientCircuitService>.Instance);
    private readonly TestRoot _root;
    private readonly HomeBlazeInstallation _installation;

    public HomeBlazeInstallationClientTests()
    {
        _root = new TestRoot(SubjectContextFactory.Create(new ServiceCollection()));
        _installation = HomeBlazeInstallationTests.CreateInstallation(HomeBlazeInstallationTests.CreateBuild(), clientCircuits: _circuits);
        _root.Installation = _installation;
    }

    [Fact]
    public void WhenAnAnonymousCircuitConnectsAndCloses_ThenItsClientComesAndGoes()
    {
        // Arrange
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());

        // Act
        _installation.ReconcileClients();
        var client = Assert.Single(_installation.Clients).Value;
        _circuits.Disconnect(circuit);
        _installation.ReconcileClients();

        // Assert
        Assert.Equal(circuit.CircuitId, client.Id);
        Assert.Equal(circuit.CircuitId, circuit.ClientId);
        Assert.False(client.IsNamed);
        Assert.StartsWith("Anonymous client (", client.Title);
        Assert.Empty(_installation.Clients);
        Assert.Equal(0, _installation.ConnectedCircuitCount);
    }

    [Fact]
    public async Task WhenAConnectedAnonymousClientIsRenamed_ThenItIsPersistedAndItsTabStoresATokenThatHashesToItsTokenHash()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        var client = _installation.Clients[circuit.CircuitId];

        // Act
        await client.RenameAsync("  Kitchen tablet ", CancellationToken.None);

        // Assert
        Assert.Equal("Kitchen tablet", client.Name);
        Assert.Equal("Kitchen tablet", circuit.ClientName);
        Assert.NotNull(client.TokenHash);
        Assert.Equal(client.TokenHash, circuit.CookieTokenHash);
        Assert.Contains(_installation, _root.Written);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var token = callbacks.StoredTokens[0];
        Assert.NotEqual(client.Id, token);
        Assert.Equal(client.TokenHash, ClientCircuitService.HashClientToken(token));
    }

    [Fact]
    public async Task WhenTheNameOfAConnectedAnonymousClientIsSetDirectly_ThenItsTabStoresAToken()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        var client = _installation.Clients[circuit.CircuitId];

        // Act
        client.Name = "Hall";

        // Assert
        Assert.NotNull(client.TokenHash);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        Assert.Equal(client.TokenHash, ClientCircuitService.HashClientToken(callbacks.StoredTokens[0]));
    }

    [Fact]
    public void WhenANameIsSetOnAClientOutsideAnInstallation_ThenNoTokenIsIssued()
    {
        // Act
        var client = new HomeBlazeClient { Name = "Hall" };

        // Assert
        Assert.Null(client.TokenHash);
    }

    [Fact]
    public async Task WhenANamedClientIsRenamed_ThenItKeepsItsTokenHash()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        var client = _installation.Clients[circuit.CircuitId];
        await client.RenameAsync("Hall", CancellationToken.None);
        var tokenHash = client.TokenHash;

        // Act
        await client.RenameAsync("Kitchen", CancellationToken.None);

        // Assert
        Assert.Equal("Kitchen", client.Name);
        Assert.NotNull(tokenHash);
        Assert.Equal(tokenHash, client.TokenHash);
        Assert.Equal(tokenHash, circuit.CookieTokenHash);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        Assert.Single(callbacks.StoredTokens);
    }

    [Fact]
    public async Task WhenANamedClientCloses_ThenItStaysOfflineAndALaterTabWithItsTokenJoinsIt()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var first = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        await _installation.Clients[first.CircuitId].RenameAsync("Hall", CancellationToken.None);
        var id = first.CircuitId;
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var token = callbacks.StoredTokens[0];

        // Act
        _circuits.Disconnect(first);
        _installation.ReconcileClients();
        var offline = _installation.Clients[id];
        var isConnectedAfterClose = offline.IsConnected;
        var second = _circuits.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        var third = _circuits.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();

        // Assert
        Assert.False(isConnectedAfterClose);
        var client = Assert.Single(_installation.Clients).Value;
        Assert.Same(offline, client);
        Assert.True(client.IsConnected);
        Assert.Equal(2, client.CircuitCount);
        Assert.Equal(id, second.ClientId);
        Assert.Equal(id, third.ClientId);
        Assert.Equal(2, _installation.ConnectedCircuitCount);
    }

    [Fact]
    public async Task WhenATabPresentsTheIdOfANamedClientAsItsCookie_ThenItDoesNotJoinItAndIsAnonymous()
    {
        // Arrange
        var first = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var named = _installation.Clients[first.CircuitId];
        await named.RenameAsync("Hall", CancellationToken.None);
        var intruderCallbacks = new FakeClientCallbacks();

        // Act
        var intruder = _circuits.Connect(named.Id, ClientRequestDetails.None, intruderCallbacks);
        _installation.ReconcileClients();
        await named.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.Equal(intruder.CircuitId, intruder.ClientId);
        Assert.Equal(string.Empty, intruder.ClientName);
        Assert.Equal(1, named.CircuitCount);
        Assert.False(_installation.Clients[intruder.CircuitId].IsNamed);
        Assert.Empty(intruderCallbacks.Notifications);
        Assert.Empty(intruderCallbacks.StoredTokens);
    }

    [Fact]
    public void WhenTheCookieTokenIsUnknown_ThenTheTabIsAnonymous()
    {
        // Arrange
        var circuit = _circuits.Connect("forgotten123", ClientRequestDetails.None, new FakeClientCallbacks());

        // Act
        _installation.ReconcileClients();

        // Assert
        Assert.Equal(circuit.CircuitId, Assert.Single(_installation.Clients).Key);
    }

    [Fact]
    public async Task WhenANamedClientIsForgotten_ThenItIsRemovedAndItsTabIsAnonymousAgain()
    {
        // Arrange
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var id = circuit.CircuitId;
        await _installation.Clients[id].RenameAsync("Hall", CancellationToken.None);
        _circuits.Disconnect(circuit);
        _installation.ReconcileClients();

        // Act
        await _installation.Clients[id].ForgetAsync(CancellationToken.None);

        // Assert
        Assert.Empty(_installation.Clients);
    }

    [Fact]
    public async Task WhenAConnectedNamedClientIsForgotten_ThenItsTabBecomesAnAnonymousClient()
    {
        // Arrange
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var id = circuit.CircuitId;
        await _installation.Clients[id].RenameAsync("Hall", CancellationToken.None);

        // Act
        await _installation.Clients[id].ForgetAsync(CancellationToken.None);

        // Assert
        var client = Assert.Single(_installation.Clients).Value;
        Assert.False(client.IsNamed);
        Assert.Null(client.TokenHash);
        Assert.True(client.IsConnected);
        Assert.Equal(string.Empty, circuit.ClientName);
        Assert.Equal(client.Id, circuit.ClientId);
    }

    [Fact]
    public async Task WhenANamedClientIsForgotten_ThenATabWithItsOldTokenIsAnonymous()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        var id = circuit.CircuitId;
        var client = _installation.Clients[id];
        await client.RenameAsync("Hall", CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var token = callbacks.StoredTokens[0];

        // Act
        await client.ForgetAsync(CancellationToken.None);
        var later = _circuits.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();

        // Assert
        Assert.Null(client.TokenHash);
        Assert.Equal(later.CircuitId, later.ClientId);
        Assert.Equal(string.Empty, later.ClientName);
        Assert.All(_installation.Clients.Values, each => Assert.False(each.IsNamed));
    }

    [Fact]
    public async Task WhenACircuitReconcilesBetweenAReloadAndItsApply_ThenTheLoadedClientsAreKept()
    {
        // Arrange
        var loadedClient = new HomeBlazeClient { Name = "Hall", TokenHash = ClientCircuitService.HashClientToken("loaded-token") };
        var loaded = new Dictionary<string, HomeBlazeClient> { ["named1234567"] = loadedClient };

        // Act
        _installation.Clients = loaded;
        var circuit = _circuits.Connect("loaded-token", ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await _installation.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var client = Assert.Single(_installation.Clients);
        Assert.Equal("named1234567", client.Key);
        Assert.Same(loadedClient, client.Value);
        Assert.True(loadedClient.IsConnected);
        Assert.Equal("named1234567", circuit.ClientId);
        Assert.Equal("Hall", circuit.ClientName);
    }

    [Fact]
    public async Task WhenTheConfigurationIsApplied_ThenUnnamedClientsWithoutCircuitAreDropped()
    {
        // Arrange
        var loaded = new Dictionary<string, HomeBlazeClient>
        {
            ["named1234567"] = new() { Name = "Hall" },
            ["anonymous123"] = new()
        };

        // Act
        _installation.Clients = loaded;
        await _installation.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var client = Assert.Single(_installation.Clients);
        Assert.Equal("named1234567", client.Key);
        Assert.Equal("named1234567", client.Value.Id);
        Assert.False(client.Value.IsConnected);
    }

    [Fact]
    public async Task WhenAClientThatAReloadReplacedIsRenamedOrForgotten_ThenItThrowsAndNothingIsWritten()
    {
        // Arrange
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var id = circuit.CircuitId;
        var replaced = _installation.Clients[id];
        await replaced.RenameAsync("Hall", CancellationToken.None);
        var writtenCount = _root.Written.Count;
        _installation.Clients = new Dictionary<string, HomeBlazeClient> { [id] = new() { Name = "Hall" } };
        await _installation.ApplyConfigurationAsync(CancellationToken.None);

        // Act & Assert
        var renameException = await Assert.ThrowsAsync<InvalidOperationException>(() => replaced.RenameAsync("Kitchen", CancellationToken.None));
        var forgetException = await Assert.ThrowsAsync<InvalidOperationException>(() => replaced.ForgetAsync(CancellationToken.None));
        Assert.Equal("The client 'Hall' is not part of the installation.", renameException.Message);
        Assert.Equal(renameException.Message, forgetException.Message);
        Assert.Equal("Hall", replaced.Name);
        Assert.Equal(writtenCount, _root.Written.Count);
    }

    [Fact]
    public async Task WhenTheConfigurationIsSavedAndLoadedIntoANewInstallation_ThenTheNamedClientIsKeptAndTheAnonymousOneIsDropped()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var named = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        var anonymous = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var namedClient = _installation.Clients[named.CircuitId];
        await namedClient.RenameAsync("Hall", CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var token = callbacks.StoredTokens[0];
        var tokenHash = namedClient.TokenHash;
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(HomeBlazeInstallation), typeof(HomeBlazeClient)]);
        var serializer = new ConfigurableSubjectSerializer(typeProvider, new ServiceCollection().BuildServiceProvider());
        var json = serializer.Serialize(_installation);
        var restartedCircuits = new ClientCircuitService(TimeProvider.System, NullLogger<ClientCircuitService>.Instance);
        var restartedRoot = new TestRoot(SubjectContextFactory.Create(new ServiceCollection()));
        var restarted = HomeBlazeInstallationTests.CreateInstallation(HomeBlazeInstallationTests.CreateBuild(), clientCircuits: restartedCircuits);
        restartedRoot.Installation = restarted;

        // Act
        serializer.UpdateConfiguration(restarted, json);
        await restarted.ApplyConfigurationAsync(CancellationToken.None);
        var offline = Assert.Single(restarted.Clients);
        var isConnectedBeforeTab = offline.Value.IsConnected;
        var tab = restartedCircuits.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        restarted.ReconcileClients();

        // Assert
        Assert.Contains(anonymous.CircuitId, json);
        Assert.Contains(tokenHash!, json);
        Assert.DoesNotContain(token, json);
        Assert.Equal(named.CircuitId, offline.Key);
        Assert.Equal(named.CircuitId, offline.Value.Id);
        Assert.Equal("Hall", offline.Value.Name);
        Assert.Equal(tokenHash, offline.Value.TokenHash);
        Assert.False(isConnectedBeforeTab);
        var client = Assert.Single(restarted.Clients).Value;
        Assert.Same(offline.Value, client);
        Assert.True(client.IsConnected);
        Assert.Equal(named.CircuitId, tab.ClientId);
        Assert.Equal("Hall", tab.ClientName);
    }

    [Fact]
    public async Task WhenNotifyingAnOfflineClient_ThenTheSendFails()
    {
        // Arrange
        var circuit = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var client = _installation.Clients[circuit.CircuitId];
        await client.RenameAsync("Hall", CancellationToken.None);
        _circuits.Disconnect(circuit);
        _installation.ReconcileClients();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None));
        Assert.Contains("not connected", exception.Message);
    }

    [Fact]
    public async Task WhenNotifyingAClientWithTwoTabsOfWhichOneFails_ThenTheOtherShowsItAndTheSendSucceeds()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var first = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        var client = _installation.Clients[first.CircuitId];
        await client.RenameAsync("Hall", CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var token = callbacks.StoredTokens[0];
        var working = new FakeClientCallbacks();
        _circuits.Connect(token, ClientRequestDetails.None, working);
        _circuits.Disconnect(first);
        _circuits.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks { FailsToShow = true });
        _installation.ReconcileClients();

        // Act
        var result = await client.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.NotNull(result.Id);
        Assert.Equal("Hello", Assert.Single(working.Notifications).Message);
    }

    [Fact]
    public async Task WhenRunning_ThenACircuitIsReflectedWithoutReconcilingByHand()
    {
        // Arrange
        await _installation.StartAsync(CancellationToken.None);
        try
        {
            // Act
            _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => _installation.ConnectedCircuitCount == 1 && _installation.Clients.Count == 1,
                message: "The circuit was not reflected");
            Assert.Single(_installation.Clients);
        }
        finally
        {
            await _installation.StopAsync(CancellationToken.None);
        }
    }
}
