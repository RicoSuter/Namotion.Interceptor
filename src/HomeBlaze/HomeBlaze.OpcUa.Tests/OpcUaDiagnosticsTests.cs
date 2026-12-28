using System.Net;
using System.Net.Sockets;
using HomeBlaze.Abstractions;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.OpcUa.Tests;

[Trait("Category", "Integration")]
public class OpcUaDiagnosticsTests
{
    [Fact]
    public async Task WhenTheServerCannotBeReached_ThenTheClientShowsTheErrorWithoutASample()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();

        // Act
        var client = testHost.AddClient(LoopbackPorts.GetFreePort());

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => client is { Status: ServiceStatus.Running, IsConnected: false, StatusMessage: not null },
            message: "The client should show the connection error.");
    }

    [Fact]
    public async Task WhenThePortOfTheServerIsReleased_ThenTheServerShowsTheErrorAndTheRecoveryWithoutASample()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();
        await testHost.LoadRootAsync();
        var port = LoopbackPorts.GetFreePort();
        using var portOwner = new TcpListener(IPAddress.IPv6Any, port) { ExclusiveAddressUse = true };
        portOwner.Server.DualMode = true;
        portOwner.Start();
        var server = testHost.AddServer(port);
        await AsyncTestHelpers.WaitUntilAsync(
            () => server is { Status: ServiceStatus.Running, IsAcceptingConnections: false, StatusMessage: not null },
            message: "The server should show that it cannot listen on the port.");

        // Act
        portOwner.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => server is { IsServerRunning: true, StatusMessage: null },
            message: "The server should show that it accepts connections.");
    }

    [Fact]
    public async Task WhenAClientConnects_ThenTheCountsAreSampled()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();
        await testHost.LoadRootAsync();
        testHost.DiagnosticsSampleInterval = TimeSpan.FromMilliseconds(100);
        var port = LoopbackPorts.GetFreePort();
        var server = testHost.AddServer(port);
        await AsyncTestHelpers.WaitUntilAsync(() => server.IsServerRunning, message: "The server should accept connections.");

        // Act
        var client = testHost.AddClient(port);

        // Assert: a session raises no signal of the server, so its count needs the sample.
        await AsyncTestHelpers.WaitUntilAsync(
            () => server.ActiveSessionCount == 1 && client.MonitoredItemCount > 0,
            message: "The counts should be sampled.");
    }

    [Fact]
    public async Task WhenTheServerStops_ThenTheClientShowsTheLostConnectionWithoutASample()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();
        await testHost.LoadRootAsync();
        var port = LoopbackPorts.GetFreePort();
        var server = testHost.AddServer(port);
        await AsyncTestHelpers.WaitUntilAsync(() => server.IsServerRunning, message: "The server should accept connections.");
        var client = testHost.AddClient(port);
        await AsyncTestHelpers.WaitUntilAsync(() => client.IsConnected == true, message: "The client should connect.");

        // Act
        await server.StopAsync();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => client.IsConnected == false, message: "The client should show the lost connection.");
        Assert.Equal(ServiceStatus.Stopped, server.Status);
        Assert.Null(server.IsAcceptingConnections);
        Assert.Null(server.StatusMessage);
    }

    [Fact]
    public async Task WhenTheClientRestartsWithAnotherServer_ThenItFollowsTheNewConnection()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();
        await testHost.LoadRootAsync();
        var port = LoopbackPorts.GetFreePort();
        var server = testHost.AddServer(port);
        await AsyncTestHelpers.WaitUntilAsync(() => server.IsServerRunning, message: "The server should accept connections.");
        var client = testHost.AddClient(LoopbackPorts.GetFreePort());
        await AsyncTestHelpers.WaitUntilAsync(() => client.StatusMessage is not null, message: "The client should show the connection error.");

        // Act
        client.ServerUrl = OpcUaTestHost.GetServerUrl(port);
        await client.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => client is { Status: ServiceStatus.Running, IsConnected: true, StatusMessage: null },
            message: "The client should show the new connection.");
    }

    [Fact]
    public async Task WhenTheClientIsStopped_ThenItsDiagnosticsAreCleared()
    {
        // Arrange
        await using var testHost = await OpcUaTestHost.StartAsync();
        var client = testHost.AddClient(LoopbackPorts.GetFreePort());
        await AsyncTestHelpers.WaitUntilAsync(() => client.StatusMessage is not null, message: "The client should show the connection error.");

        // Act
        await client.StopAsync();

        // Assert
        Assert.Equal(ServiceStatus.Stopped, client.Status);
        Assert.Null(client.IsConnected);
        Assert.Null(client.StatusMessage);
        Assert.Null(client.MonitoredItemCount);
    }
}
