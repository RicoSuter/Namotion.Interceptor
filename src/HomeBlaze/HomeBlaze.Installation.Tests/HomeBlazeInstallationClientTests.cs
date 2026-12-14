using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Installation.Tests.Testing;
using HomeBlaze.Services;
using HomeBlaze.Services.Clients;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Tracking.Parent;
using Xunit;

namespace HomeBlaze.Installation.Tests;

public class HomeBlazeInstallationClientTests : InstallationClientTestBase
{
    [Fact]
    public void WhenANameIsSetOnAClientOutsideAnInstallation_ThenNoTokenIsIssued()
    {
        // Act
        var client = new HomeBlazeClient { Name = "Hall" };

        // Assert
        Assert.Null(client.TokenHash);
    }

    [Fact]
    public async Task WhenATabIsNamedLikeALoadedClientWithoutTokenHash_ThenATokenIsIssuedAndStored()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var openCircuit = CircuitService.Connect(null, ClientRequestDetails.None, callbacks);
        var loaded = new HomeBlazeClient { Name = "Hall" };
        Installation.Clients = new Dictionary<string, HomeBlazeClient> { [openCircuit.CircuitId] = loaded };
        var client = Installation.Clients[openCircuit.CircuitId];
        Assert.Null(client.TokenHash);

        // Act
        await NameAsync(openCircuit, "Hall");

        // Assert
        var token = await WaitForStoredTokenAsync(callbacks);
        Assert.NotNull(client.TokenHash);
        Assert.Equal(client.TokenHash, ClientCircuitService.HashClientToken(token));
    }

    [Fact]
    public async Task WhenANamedClientIsRenamed_ThenItKeepsItsTokenHash()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var (openCircuit, client) = await ConnectNamedAsync("Hall", callbacks);
        var tokenHash = client.TokenHash;

        // Act
        await client.RenameAsync("  Kitchen ", CancellationToken.None);

        // Assert
        Assert.Equal("Kitchen", client.Name);
        Assert.NotNull(tokenHash);
        Assert.Equal(tokenHash, client.TokenHash);
        Assert.Equal(tokenHash, openCircuit.CookieTokenHash);
        await WaitForStoredTokenAsync(callbacks);
        Assert.Single(callbacks.StoredTokens);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task WhenTheNameOfANamedClientIsSetEmpty_ThenItThrowsAndTheClientStays(string name)
    {
        // Arrange
        var (openCircuit, client) = await ConnectNamedAsync("Hall");

        // Act & Assert
        var exception = Assert.Throws<InvalidOperationException>(() => client.Name = name);
        Assert.Contains("Forget", exception.Message);
        Assert.Equal("Hall", client.Name);
        Assert.Same(client, Assert.Single(Installation.Clients).Value);
        Assert.Same(client, Installation.Circuits[openCircuit.CircuitId].Client);
    }

    [Fact]
    public async Task WhenANamedClientCloses_ThenItStaysOfflineAndALaterTabWithItsTokenJoinsIt()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var (first, _) = await ConnectNamedAsync("Hall", callbacks);
        var id = first.CircuitId;
        var token = await WaitForStoredTokenAsync(callbacks);

        // Act
        CircuitService.Disconnect(first);
        Installation.ReconcileClients();
        var offline = Installation.Clients[id];
        var isConnectedAfterClose = offline.IsConnected;
        var second = CircuitService.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        var third = CircuitService.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        Installation.ReconcileClients();

        // Assert
        Assert.False(isConnectedAfterClose);
        var client = Assert.Single(Installation.Clients).Value;
        Assert.Same(offline, client);
        Assert.True(client.IsConnected);
        Assert.Equal(2, client.CircuitCount);
        Assert.Equal(id, second.ClientId);
        Assert.Equal(id, third.ClientId);
        Assert.Equal(2, Installation.ConnectedCircuitCount);
        Assert.Equal(third.ConnectedAt, client.LastConnected);
    }

    [Fact]
    public async Task WhenATabPresentsTheIdOfANamedClientAsItsCookie_ThenItDoesNotJoinItAndIsAnonymous()
    {
        // Arrange
        var (_, named) = await ConnectNamedAsync("Hall");
        var intruderCallbacks = new FakeClientCallbacks();

        // Act
        var intruder = CircuitService.Connect(named.Id, ClientRequestDetails.None, intruderCallbacks);
        Installation.ReconcileClients();
        await named.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.Equal(intruder.CircuitId, intruder.ClientId);
        Assert.Equal(string.Empty, intruder.ClientName);
        Assert.Equal(1, named.CircuitCount);
        Assert.Same(named, Assert.Single(Installation.Clients).Value);
        Assert.Null(Installation.Circuits[intruder.CircuitId].Client);
        Assert.Empty(intruderCallbacks.Notifications);
        Assert.Empty(intruderCallbacks.StoredTokens);
    }

    [Fact]
    public void WhenTheCookieTokenIsUnknown_ThenTheTabIsAnonymous()
    {
        // Arrange
        var openCircuit = CircuitService.Connect("forgotten123", ClientRequestDetails.None, new FakeClientCallbacks());

        // Act
        Installation.ReconcileClients();

        // Assert
        Assert.Empty(Installation.Clients);
        Assert.Null(Assert.Single(Installation.Circuits).Value.Client);
        Assert.Equal(openCircuit.CircuitId, openCircuit.ClientId);
    }

    [Fact]
    public async Task WhenAnOfflineNamedClientIsForgotten_ThenItIsRemovedAndSaved()
    {
        // Arrange
        var (openCircuit, client) = await ConnectNamedAsync("Hall");
        CircuitService.Disconnect(openCircuit);
        Installation.ReconcileClients();
        var writtenCount = Root.Written.Count;

        // Act
        await client.ForgetAsync(CancellationToken.None);

        // Assert
        Assert.Empty(Installation.Clients);
        Assert.Empty(client.GetParents());
        Assert.Equal(writtenCount + 1, Root.Written.Count);
    }

    [Fact]
    public async Task WhenAConnectedNamedClientIsForgotten_ThenItIsRemovedAndSavedAndItsCircuitIsAnonymous()
    {
        // Arrange
        var (openCircuit, client) = await ConnectNamedAsync("Hall");
        var id = openCircuit.CircuitId;
        var circuit = Installation.Circuits[id];
        var writtenCount = Root.Written.Count;

        // Act
        await client.ForgetAsync(CancellationToken.None);

        // Assert
        Assert.Empty(Installation.Clients);
        Assert.Same(circuit, Assert.Single(Installation.Circuits).Value);
        Assert.Null(circuit.Client);
        Assert.StartsWith("Anonymous (", circuit.Title);
        Assert.Equal(string.Empty, openCircuit.ClientName);
        Assert.Equal(id, openCircuit.ClientId);
        Assert.Equal(writtenCount + 1, Root.Written.Count);
        Assert.Same(Installation, Root.Written[^1]);
    }

    [Fact]
    public async Task WhenANamedClientIsForgotten_ThenATabWithItsOldTokenIsAnonymous()
    {
        // Arrange
        var callbacks = new FakeClientCallbacks();
        var (_, client) = await ConnectNamedAsync("Hall", callbacks);
        var token = await WaitForStoredTokenAsync(callbacks);

        // Act
        await client.ForgetAsync(CancellationToken.None);
        var later = CircuitService.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks());
        Installation.ReconcileClients();

        // Assert
        Assert.Equal(later.CircuitId, later.ClientId);
        Assert.Equal(string.Empty, later.ClientName);
        Assert.Empty(Installation.Clients);
        Assert.All(Installation.Circuits.Values, circuit => Assert.Null(circuit.Client));
    }

    [Fact]
    public async Task WhenACircuitReconcilesBetweenAReloadAndItsApply_ThenTheLoadedClientsAreKept()
    {
        // Arrange
        var loadedClient = new HomeBlazeClient { Name = "Hall", TokenHash = ClientCircuitService.HashClientToken("loaded-token") };
        var loaded = new Dictionary<string, HomeBlazeClient> { ["named1234567"] = loadedClient };

        // Act
        Installation.Clients = loaded;
        var openCircuit = CircuitService.Connect("loaded-token", ClientRequestDetails.None, new FakeClientCallbacks());
        Installation.ReconcileClients();
        await Installation.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var client = Assert.Single(Installation.Clients);
        Assert.Equal("named1234567", client.Key);
        Assert.Same(loadedClient, client.Value);
        Assert.True(loadedClient.IsConnected);
        Assert.Same(Installation.Circuits[openCircuit.CircuitId], Assert.Single(loadedClient.Circuits).Value);
        Assert.Equal("named1234567", openCircuit.ClientId);
        Assert.Equal("Hall", openCircuit.ClientName);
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
        Installation.Clients = loaded;
        await Installation.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        var client = Assert.Single(Installation.Clients);
        Assert.Equal("named1234567", client.Key);
        Assert.Equal("named1234567", client.Value.Id);
        Assert.False(client.Value.IsConnected);
    }

    [Fact]
    public async Task WhenAClientThatAReloadReplacedIsRenamedOrForgotten_ThenItThrowsAndNothingIsWritten()
    {
        // Arrange
        var (openCircuit, replaced) = await ConnectNamedAsync("Hall");
        var writtenCount = Root.Written.Count;
        Installation.Clients = new Dictionary<string, HomeBlazeClient> { [openCircuit.CircuitId] = new() { Name = "Hall" } };
        await Installation.ApplyConfigurationAsync(CancellationToken.None);

        // Act & Assert
        var renameException = await Assert.ThrowsAsync<InvalidOperationException>(() => replaced.RenameAsync("Kitchen", CancellationToken.None));
        var forgetException = await Assert.ThrowsAsync<InvalidOperationException>(() => replaced.ForgetAsync(CancellationToken.None));
        Assert.Equal("The client 'Hall' is not part of the installation.", renameException.Message);
        Assert.Equal(renameException.Message, forgetException.Message);
        Assert.Equal("Hall", replaced.Name);
        Assert.Equal(writtenCount, Root.Written.Count);
    }

    [Fact]
    public async Task WhenTheInstallationFileIsReloadedWhileATabIsOpen_ThenTheLoadedClientGetsItsCircuitBack()
    {
        // Arrange
        var (openCircuit, replaced) = await ConnectNamedAsync("Hall");
        var id = openCircuit.CircuitId;
        var circuit = Installation.Circuits[id];
        var loaded = new HomeBlazeClient { Name = "Hall", TokenHash = replaced.TokenHash };

        // Act
        Installation.Clients = new Dictionary<string, HomeBlazeClient> { [id] = loaded };
        await Installation.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        Assert.Same(loaded, Assert.Single(Installation.Clients).Value);
        Assert.Same(circuit, Assert.Single(Installation.Circuits).Value);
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
        var anonymous = CircuitService.Connect(null, ClientRequestDetails.None, new FakeClientCallbacks());
        var (named, namedClient) = await ConnectNamedAsync("Hall", callbacks);
        var token = await WaitForStoredTokenAsync(callbacks);
        var tokenHash = namedClient.TokenHash;
        var typeProvider = new TypeProvider();
        typeProvider.AddTypes([typeof(HomeBlazeInstallation), typeof(HomeBlazeClient)]);
        var serializer = new ConfigurableSubjectSerializer(typeProvider, new ServiceCollection().BuildServiceProvider());
        var json = serializer.Serialize(Installation);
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
        var (openCircuit, client) = await ConnectNamedAsync("Hall");
        CircuitService.Disconnect(openCircuit);
        Installation.ReconcileClients();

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
        var (first, client) = await ConnectNamedAsync("Hall", callbacks);
        var token = await WaitForStoredTokenAsync(callbacks);
        var working = new FakeClientCallbacks();
        CircuitService.Connect(token, ClientRequestDetails.None, working);
        CircuitService.Disconnect(first);
        CircuitService.Connect(token, ClientRequestDetails.None, new FakeClientCallbacks { FailsToShow = true });
        Installation.ReconcileClients();

        // Act
        var result = await client.SendNotificationAsync(new Notification { Message = "Hello" }, CancellationToken.None);

        // Assert
        Assert.NotNull(result.Id);
        Assert.Equal("Hello", Assert.Single(working.Notifications).Message);
    }
}
