using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Modbus.Tests.Testing;
using Namotion.Interceptor.Testing;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Modbus.Tests.Client;

[Trait("Category", "Integration")]
[Collection(ModbusIntegrationCollection.Name)]
public partial class ModbusConnectPacingTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromHours(1);
    private static readonly TimeSpan ShortBound = TimeSpan.FromMilliseconds(300);

    [InterceptorSubject]
    public partial class PacedDevice : IModbusDiscovery
    {
        [ModbusRegister(10, ModbusDataType.U16)]
        public partial int? First { get; set; }

        [ModbusRegister(20, ModbusDataType.U16)]
        public partial int? Second { get; set; }

        public async Task DiscoverAsync(ModbusDiscoveryContext context, CancellationToken cancellationToken)
        {
            await context.ReadHoldingRegistersAsync(0, 1, cancellationToken: cancellationToken);
            await context.ReadHoldingRegistersAsync(1, 1, cancellationToken: cancellationToken);
        }
    }

    private static async Task AssertRequestCountStaysAsync(ModbusTestServer server, int count)
    {
        var exception = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => server.Requests.Count != count, ShortBound));
        Assert.IsType<TimeoutException>(exception);
    }

    // The client records the end of a request after it processed the reply, so one advance can come too early and is
    // repeated. The condition is checked before each advance, so no advance follows the progress it waits for.
    private static Task AdvanceUntilAsync(FakeTimeProvider clock, Func<bool> condition)
        => AsyncTestHelpers.WaitUntilAsync(() =>
        {
            if (condition())
            {
                return true;
            }

            clock.Advance(Delay);
            return false;
        });

    private static async Task AdvanceUntilRequestCountAsync(ModbusTestServer server, FakeTimeProvider clock, int count)
    {
        await AdvanceUntilAsync(clock, () => server.Requests.Count == count);
        await AssertRequestCountStaysAsync(server, count);
    }

    private static async Task<(ModbusTestServer Server, FakeTimeProvider Clock, PacedDevice Device, ModbusSubjectClientSource Source)> StartAsync(
        TimeSpan pollingInterval)
    {
        var server = new ModbusTestServer();
        server.Start();
        server.SetHoldingRegister<ushort>(10, 11);
        server.SetHoldingRegister<ushort>(20, 22);

        var clock = new FakeTimeProvider();
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle();
        var device = new PacedDevice(context);
        var source = device.CreateModbusClientSource(
            new ModbusClientConfiguration
            {
                Host = "127.0.0.1",
                Port = server.Port,
                PollingInterval = pollingInterval,
                RetryTime = TimeSpan.FromMilliseconds(200),
                // Longer than the fake-clock pauses are waited on, so a slow runner never times out a request.
                RequestTimeout = TimeSpan.FromSeconds(30),
                ConnectRequestDelay = Delay,
                TimeProvider = clock
            },
            NullLogger.Instance);

        await source.StartAsync(CancellationToken.None);
        return (server, clock, device, source);
    }

    private static async Task LoadInitialStateAsync(ModbusTestServer server, FakeTimeProvider clock, bool isPollingIdle)
    {
        await AsyncTestHelpers.WaitUntilAsync(() => server.Requests.Count == 1);
        await AssertRequestCountStaysAsync(server, 1);
        await AdvanceUntilRequestCountAsync(server, clock, 2);
        await AdvanceUntilRequestCountAsync(server, clock, 3);

        // The last request of the initial load ends the pacing, so a polling source sends further requests unpaced.
        if (isPollingIdle)
        {
            await AdvanceUntilRequestCountAsync(server, clock, 4);
        }
        else
        {
            await AdvanceUntilAsync(clock, () => server.Requests.Count >= 4);
        }
    }

    private static int CountDiscoveryRequests(ModbusTestServer server, int address)
        => server.Requests.Count(request => request.Address == address);

    [Fact]
    public async Task WhenTheSourceConnects_ThenDiscoveryReadsAndTheInitialLoadArePaced()
    {
        // Arrange
        var (server, clock, device, source) = await StartAsync(TimeSpan.FromHours(1));
        using (server)
        {
            try
            {
                // Act
                await LoadInitialStateAsync(server, clock, isPollingIdle: true);

                // Assert
                await AsyncTestHelpers.WaitUntilAsync(() => device.First == 11 && device.Second == 22);
            }
            finally
            {
                await source.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task WhenTheInitialLoadCompleted_ThenPollsAreNotPaced()
    {
        // Arrange
        var (server, clock, device, source) = await StartAsync(TimeSpan.FromMilliseconds(50));
        using (server)
        {
            try
            {
                await LoadInitialStateAsync(server, clock, isPollingIdle: false);
                await AsyncTestHelpers.WaitUntilAsync(() => device.First == 11 && device.Second == 22);

                // Act & Assert
                await AsyncTestHelpers.WaitUntilAsync(() => server.Requests.Count >= 8);
            }
            finally
            {
                await source.DisposeAsync();
            }
        }
    }

    [Fact]
    public async Task WhenTheSourceReconnects_ThenTheConnectIsPacedAgain()
    {
        // Arrange
        var (server, clock, device, source) = await StartAsync(TimeSpan.FromMilliseconds(100));
        using (server)
        {
            try
            {
                await LoadInitialStateAsync(server, clock, isPollingIdle: false);
                await AsyncTestHelpers.WaitUntilAsync(() => device.First == 11 && device.Second == 22);

                // Act
                await ((IFaultInjectable)source).InjectFaultAsync(FaultType.Disconnect, CancellationToken.None);

                // Assert
                // Polls read other addresses, so the discovery reads at addresses 0 and 1 tell the connects apart.
                await AsyncTestHelpers.WaitUntilAsync(() => CountDiscoveryRequests(server, 0) == 2);
                var exception = await Record.ExceptionAsync(() =>
                    AsyncTestHelpers.WaitUntilAsync(() => CountDiscoveryRequests(server, 1) == 2, ShortBound));
                Assert.IsType<TimeoutException>(exception);
                await AdvanceUntilAsync(clock, () => CountDiscoveryRequests(server, 1) == 2);
            }
            finally
            {
                await source.DisposeAsync();
            }
        }
    }
}
