using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Modbus.Client.Transport;
using Namotion.Interceptor.Modbus.Tests.Testing;
using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Modbus.Tests.Client.Transport;

[Trait("Category", "Integration")]
[Collection(ModbusIntegrationCollection.Name)]
public class ModbusConnectionPacingTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan ShortBound = TimeSpan.FromMilliseconds(300);

    private static Task<ModbusConnection> ConnectAsync(ModbusTestServer server, FakeTimeProvider clock)
        => ModbusConnection.ConnectAsync("127.0.0.1", server.Port, TimeSpan.FromSeconds(30), clock, CancellationToken.None);

    private static Task ReadAsync(ModbusConnection connection, int address = 0, CancellationToken cancellationToken = default)
        => connection.ReadAsync(1, ModbusAddressSpace.HoldingRegister, address, 1, cancellationToken);

    private static async Task AssertRequestCountStaysAsync(ModbusTestServer server, Task read, int count)
    {
        var exception = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => server.Requests.Count != count, ShortBound));
        Assert.IsType<TimeoutException>(exception);
        Assert.False(read.IsCompleted);
    }

    [Fact]
    public async Task WhenRequestDelayIsSet_ThenTheNextRequestWaitsUntilTheDelayPassedSinceTheLastReply()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        var clock = new FakeTimeProvider();
        using var connection = await ConnectAsync(server, clock);
        connection.RequestDelay = Delay;
        await ReadAsync(connection);

        // Act
        var second = ReadAsync(connection);
        await AssertRequestCountStaysAsync(server, second, 1);
        clock.Advance(Delay - TimeSpan.FromMilliseconds(1));
        await AssertRequestCountStaysAsync(server, second, 1);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await second.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task WhenTheFirstRequestOfAConnectionIsSent_ThenItIsNotDelayed()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();

        // Timestamp 0 is "now" on this clock, so a missing first-request guard would see no time elapsed.
        using var connection = await ConnectAsync(server, new FakeTimeProvider(DateTimeOffset.MinValue));
        connection.RequestDelay = TimeSpan.FromHours(1);

        // Act
        await ReadAsync(connection).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task WhenRequestDelayIsZero_ThenRequestsAreNotDelayed()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        using var connection = await ConnectAsync(server, new FakeTimeProvider());

        // Act
        await ReadAsync(connection).WaitAsync(TestTimeouts.Default);
        await ReadAsync(connection).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task WhenTheDeviceRejectsARequest_ThenTheNextRequestStillWaits()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        server.RejectAddress(ModbusAddressSpace.HoldingRegister, 5);
        var clock = new FakeTimeProvider();
        using var connection = await ConnectAsync(server, clock);
        connection.RequestDelay = Delay;
        await Assert.ThrowsAsync<ModbusResponseException>(() => ReadAsync(connection, 5));

        // Act
        var next = ReadAsync(connection);
        await AssertRequestCountStaysAsync(server, next, 1);
        clock.Advance(Delay);
        await next.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task WhenTheTokenIsCanceledDuringThePause_ThenTheReadThrowsAndTheConnectionStaysUsable()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        server.SetHoldingRegister<short>(0, 7);
        var clock = new FakeTimeProvider();
        using var connection = await ConnectAsync(server, clock);
        connection.RequestDelay = Delay;
        await ReadAsync(connection);
        using var cancellation = new CancellationTokenSource();

        // Act
        var canceled = ReadAsync(connection, cancellationToken: cancellation.Token);
        await AssertRequestCountStaysAsync(server, canceled, 1);
        await cancellation.CancelAsync();
        var exception = await Record.ExceptionAsync(() => canceled);
        connection.RequestDelay = TimeSpan.Zero;
        var afterwards = (await connection.ReadAsync(
            1, ModbusAddressSpace.HoldingRegister, 0, 1, CancellationToken.None)).ToArray();

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        Assert.Equal(new byte[] { 0x00, 0x07 }, afterwards);
        Assert.Equal(2, server.Requests.Count);
    }

    [Fact]
    public async Task WhenTheConnectionIsDisposedDuringThePause_ThenTheReadEndsWithoutWaitingForTheDelay()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        var clock = new FakeTimeProvider();
        using var connection = await ConnectAsync(server, clock);
        connection.RequestDelay = TimeSpan.FromHours(1);
        await ReadAsync(connection);
        var paused = ReadAsync(connection);
        await AssertRequestCountStaysAsync(server, paused, 1);

        // Act
        connection.Dispose();

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => paused.WaitAsync(TestTimeouts.Default));
        Assert.Single(server.Requests);
    }
}
