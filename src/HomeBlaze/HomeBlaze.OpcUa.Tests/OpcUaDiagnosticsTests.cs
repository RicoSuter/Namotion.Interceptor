using HomeBlaze.Abstractions;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.OpcUa.Tests;

/// <summary>
/// The clock of the sample interval stands still unless a test advances it, so without an advance only a signal of the
/// connector can update a property.
/// </summary>
[Trait("Category", "Integration")]
public class OpcUaDiagnosticsTests
{
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task WhenTheServerCannotBeReached_ThenTheClientShowsTheErrorWithoutASample()
    {
        // Arrange
        await using var host = await OpcUaTestHost.StartAsync();

        // Act
        var client = host.AddClient(LoopbackPorts.GetFreePort());

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => client is { Status: ServiceStatus.Running, IsConnected: false, StatusMessage: not null },
            message: "The client should show the connection error.");
    }

    [Fact]
    public async Task WhenTheServerAcceptsConnectionsAndTheClientConnects_ThenBothShowItWithoutASample()
    {
        // Arrange
        await using var host = await OpcUaTestHost.StartAsync();
        var port = LoopbackPorts.GetFreePort();

        // Act
        var server = host.AddServer(port);
        await AsyncTestHelpers.WaitUntilAsync(() => server.IsServerRunning, message: "The server should show that it accepts connections.");
        var client = host.AddClient(port);
        await AsyncTestHelpers.WaitUntilAsync(() => client.IsConnected == true, message: "The client should show that it is connected.");

        // Assert: a session raises no signal of the server, so its count needs the sample.
        await AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                host.Clock.Advance(SampleInterval);
                return server.ActiveSessionCount == 1 && client.MonitoredItemCount > 0;
            },
            message: "The counts should be sampled.");
    }

    [Fact]
    public async Task WhenTheServerStops_ThenTheClientShowsTheLostConnectionWithoutASample()
    {
        // Arrange
        await using var host = await OpcUaTestHost.StartAsync();
        var port = LoopbackPorts.GetFreePort();
        var server = host.AddServer(port);
        await AsyncTestHelpers.WaitUntilAsync(() => server.IsServerRunning, message: "The server should accept connections.");
        var client = host.AddClient(port);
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
        await using var host = await OpcUaTestHost.StartAsync();
        var port = LoopbackPorts.GetFreePort();
        var server = host.AddServer(port);
        await AsyncTestHelpers.WaitUntilAsync(() => server.IsServerRunning, message: "The server should accept connections.");
        var client = host.AddClient(LoopbackPorts.GetFreePort());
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
        await using var host = await OpcUaTestHost.StartAsync();
        var client = host.AddClient(LoopbackPorts.GetFreePort());
        await AsyncTestHelpers.WaitUntilAsync(() => client.StatusMessage is not null, message: "The client should show the connection error.");

        // Act: a pending signal of the stopped connector or a sample must not bring the values back.
        await client.StopAsync();
        host.Clock.Advance(SampleInterval);

        // Assert
        Assert.Equal(ServiceStatus.Stopped, client.Status);
        Assert.Null(client.IsConnected);
        Assert.Null(client.StatusMessage);
        Assert.Null(client.MonitoredItemCount);
    }
}
