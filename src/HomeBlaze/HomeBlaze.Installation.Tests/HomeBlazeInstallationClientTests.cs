using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Installation.Tests.Testing;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking.Parent;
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
        var connection = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var client = _installation.Clients[connection.CircuitId];
        var tokenHash = client.TokenHash;

        // Act
        await client.RenameAsync("  Kitchen ", CancellationToken.None);

        // Assert
        Assert.Equal("Kitchen", client.Name);
        Assert.NotNull(tokenHash);
        Assert.Equal(tokenHash, client.TokenHash);
        Assert.Equal(tokenHash, connection.CookieTokenHash);
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        Assert.Single(callbacks.StoredTokens);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task WhenTheNameOfANamedClientIsSetEmpty_ThenItThrowsAndTheClientStays(string name)
    {
        // Arrange
        var connection = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var client = _installation.Clients[connection.CircuitId];

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => client.Name = name);
        Assert.Contains("Forget", exception.Message);
        Assert.Equal("Hall", client.Name);
        Assert.Same(client, Assert.Single(_installation.Clients).Value);
        Assert.Same(client, _installation.Circuits[connection.CircuitId].Client);
    }

    [Fact]
    public async Task WhenANamedClientCloses_ThenItStaysOfflineAndALaterTabWithItsTokenJoinsIt()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var first = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        await NameAsync(first, "Hall");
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
        Assert.Equal(third.ConnectedAt, client.LastConnected);
    }

    [Fact]
    public async Task WhenATabPresentsTheIdOfANamedClientAsItsCookie_ThenItDoesNotJoinItAndIsAnonymous()
    {
        // Arrange
        var first = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(first, "Hall");
        var named = _installation.Clients[first.CircuitId];
        var intruderCallbacks = new FakeClientCallbacks();

        // Act
        var intruder = _circuits.Connect(named.Id, ClientRequestDetails.None, intruderCallbacks);
        _installation.ReconcileClients();
        await named.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.Equal(intruder.CircuitId, intruder.ClientId);
        Assert.Equal(string.Empty, intruder.ClientName);
        Assert.Equal(1, named.CircuitCount);
        Assert.Same(named, Assert.Single(_installation.Clients).Value);
        Assert.Null(_installation.Circuits[intruder.CircuitId].Client);
        Assert.Empty(intruderCallbacks.Notifications);
        Assert.Empty(intruderCallbacks.StoredTokens);
    }

    [Fact]
    public void WhenTheCookieTokenIsUnknown_ThenTheTabIsAnonymous()
    {
        // Arrange
        var connection = _circuits.Connect("forgotten123", ClientRequestDetails.None, new FakeClientCallbacks());

        // Act
        _installation.ReconcileClients();

        // Assert
        Assert.Empty(_installation.Clients);
        Assert.Null(Assert.Single(_installation.Circuits).Value.Client);
        Assert.Equal(connection.CircuitId, connection.ClientId);
    }

    [Fact]
    public async Task WhenAnOfflineNamedClientIsForgotten_ThenItIsRemovedAndSaved()
    {
        // Arrange
        var connection = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var id = connection.CircuitId;
        await NameAsync(connection, "Hall");
        _circuits.Disconnect(connection);
        _installation.ReconcileClients();
        var writtenCount = _root.Written.Count;
        var client = _installation.Clients[id];

        // Act
        await client.ForgetAsync(CancellationToken.None);

        // Assert
        Assert.Empty(_installation.Clients);
        Assert.Empty(client.GetParents());
        Assert.Equal(writtenCount + 1, _root.Written.Count);
    }

    [Fact]
    public async Task WhenAConnectedNamedClientIsForgotten_ThenItIsRemovedAndSavedAndItsCircuitIsAnonymous()
    {
        // Arrange
        var connection = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var id = connection.CircuitId;
        await NameAsync(connection, "Hall");
        var circuit = _installation.Circuits[id];
        var writtenCount = _root.Written.Count;

        // Act
        await _installation.Clients[id].ForgetAsync(CancellationToken.None);

        // Assert
        Assert.Empty(_installation.Clients);
        Assert.Same(circuit, Assert.Single(_installation.Circuits).Value);
        Assert.Null(circuit.Client);
        Assert.StartsWith("Anonymous (", circuit.Title);
        Assert.Equal(string.Empty, connection.ClientName);
        Assert.Equal(id, connection.ClientId);
        Assert.Equal(writtenCount + 1, _root.Written.Count);
        Assert.Same(_installation, _root.Written[^1]);
    }

    [Fact]
    public async Task WhenANamedClientIsForgotten_ThenATabWithItsOldTokenIsAnonymous()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var connection = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var client = _installation.Clients[connection.CircuitId];
        await AsyncTestHelpers.WaitUntilAsync(() => callbacks.StoredTokens.Count == 1, message: "The token was not stored");
        var token = callbacks.StoredTokens[0];

        // Act
        await client.ForgetAsync(CancellationToken.None);
        var later = _circuits.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();

        // Assert
        Assert.Equal(later.CircuitId, later.ClientId);
        Assert.Equal(string.Empty, later.ClientName);
        Assert.Empty(_installation.Clients);
        Assert.All(_installation.Circuits.Values, circuit => Assert.Null(circuit.Client));
    }

    [Fact]
    public async Task WhenACircuitReconcilesBetweenAReloadAndItsApply_ThenTheLoadedClientsAreKept()
    {
        // Arrange
        var loadedClient = new HomeBlazeClient { Name = "Hall", TokenHash = ClientCircuitService.HashClientToken("loaded-token") };
        var loaded = new Dictionary<string, HomeBlazeClient> { ["named1234567"] = loadedClient };

        // Act
        _installation.Clients = loaded;
        var connection = _circuits.Connect("loaded-token", ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await _installation.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var client = Assert.Single(_installation.Clients);
        Assert.Equal("named1234567", client.Key);
        Assert.Same(loadedClient, client.Value);
        Assert.True(loadedClient.IsConnected);
        Assert.Same(_installation.Circuits[connection.CircuitId], Assert.Single(loadedClient.Circuits).Value);
        Assert.Equal("named1234567", connection.ClientId);
        Assert.Equal("Hall", connection.ClientName);
    }

    [Fact]
    public async Task WhenTheConfigurationIsApplied_ThenLoadedClientsWithoutNameAreDropped()
    {
        // Arrange
        var loaded = new Dictionary<string, HomeBlazeClient>
        {
            ["named1234567"] = new() { Name = "Hall" },
            ["unnamed12345"] = new()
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
        var connection = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var id = connection.CircuitId;
        await NameAsync(connection, "Hall");
        var replaced = _installation.Clients[id];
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
    public async Task WhenTheInstallationFileIsReloadedWhileATabIsOpen_ThenTheLoadedClientGetsItsCircuitBack()
    {
        // Arrange
        var connection = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        var id = connection.CircuitId;
        await NameAsync(connection, "Hall");
        var replaced = _installation.Clients[id];
        var circuit = _installation.Circuits[id];
        var loaded = new HomeBlazeClient { Name = "Hall", TokenHash = replaced.TokenHash };

        // Act
        _installation.Clients = new Dictionary<string, HomeBlazeClient> { [id] = loaded };
        await _installation.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Same(loaded, Assert.Single(_installation.Clients).Value);
        Assert.Same(circuit, Assert.Single(_installation.Circuits).Value);
        Assert.Same(circuit, Assert.Single(loaded.Circuits).Value);
        Assert.Same(loaded, circuit.Client);
        Assert.True(loaded.IsConnected);
        Assert.Empty(replaced.GetParents());
        Assert.Single(circuit.GetParents(), parent => parent.Property.Subject == loaded);
        Assert.Equal(2, circuit.GetParents().Length);
    }

    [Fact]
    public async Task WhenTheConfigurationIsSavedWhileATabIsOpen_ThenTheSavedClientHasNoCircuits()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var named = _circuits.Connect(null, ClientRequestDetails.None, callbacks);
        var anonymous = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(named, "Hall");
        var namedClient = _installation.Clients[named.CircuitId];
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
        Assert.DoesNotContain("Circuits", json);
        Assert.DoesNotContain(anonymous.CircuitId, json);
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
        Assert.Same(restarted.Circuits[tab.CircuitId], Assert.Single(client.Circuits).Value);
        Assert.Equal(named.CircuitId, tab.ClientId);
        Assert.Equal("Hall", tab.ClientName);
    }

    [Fact]
    public async Task WhenNotifyingAnOfflineClient_ThenTheSendFails()
    {
        // Arrange
        var connection = _circuits.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        _installation.ReconcileClients();
        await NameAsync(connection, "Hall");
        var client = _installation.Clients[connection.CircuitId];
        _circuits.Disconnect(connection);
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
        await NameAsync(first, "Hall");
        var client = _installation.Clients[first.CircuitId];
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

    private Task NameAsync(ClientCircuit connection, string name) =>
        _installation.NameCircuitAsync(connection.CircuitId, name, CancellationToken.None);
}
