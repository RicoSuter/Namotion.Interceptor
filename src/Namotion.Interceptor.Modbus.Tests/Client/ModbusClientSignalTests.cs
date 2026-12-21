using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using FluentModbus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Client;
using Namotion.Interceptor.Modbus.Tests.Testing;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Modbus.Tests.Client;

[Trait("Category", "Integration")]
[Collection(ModbusIntegrationCollection.Name)]
public partial class ModbusClientSignalTests
{
    [InterceptorSubject]
    public partial class CounterDevice
    {
        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Counter { get; set; }
    }

    private static (CounterDevice Device, ModbusSubjectClientSource Source) CreateSource(ModbusTestServer server, TimeSpan pollingInterval, ILogger? logger = null)
    {
        var device = new CounterDevice(InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle());
        var source = device.CreateModbusClientSource(
            new ModbusClientConfiguration
            {
                Host = "127.0.0.1",
                Port = server.Port,
                PollingInterval = pollingInterval,
                RetryTime = TimeSpan.FromMilliseconds(100)
            },
            logger ?? NullLogger.Instance);
        return (device, source);
    }

    [Fact]
    public async Task WhenAPollCompletes_ThenItsValuesAreAppliedBeforeTheSignal()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        server.SetHoldingRegister<ushort>(1, 42);
        var (device, source) = CreateSource(server, TimeSpan.FromMilliseconds(100));
        await using var sourceLifetime = source;

        // The signal runs on the thread that applies the polls, so both callbacks read the poll they belong to.
        long changePoll = 0;
        var signals = new ConcurrentQueue<(long TotalPolls, int? Counter)>();
        using var subscription = ((IInterceptorSubject)device).Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => change.Property.Name == nameof(CounterDevice.Counter) && change.GetNewValue<int?>() == 43)
            .Subscribe(_ => Volatile.Write(ref changePoll, source.Diagnostics.Polling.TotalPolls));
        source.PollCompleted += () => signals.Enqueue((source.Diagnostics.Polling.TotalPolls, device.Counter));

        // Act
        await source.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => signals.Any(signal => signal is { TotalPolls: >= 1, Counter: 42 }), message: "The initial load should signal.");
        server.SetHoldingRegister<ushort>(1, 43);
        await AsyncTestHelpers.WaitUntilAsync(
            () => Volatile.Read(ref changePoll) > 0 && signals.Any(signal => signal.TotalPolls > Volatile.Read(ref changePoll)),
            message: "The poll that read the new value and a later one should signal.");

        // Assert
        Assert.DoesNotContain(signals, signal => signal.TotalPolls >= 1 && signal.Counter is null);
        Assert.Contains(signals, signal => signal.TotalPolls == changePoll);
        Assert.All(signals.Where(signal => signal.TotalPolls >= changePoll), signal => Assert.Equal(43, signal.Counter));
    }

    [Fact]
    public async Task WhenTheInitialLoadCompletes_ThenItIsSignaledWithoutWaitingForAPoll()
    {
        // Arrange: the first poll comes long after the test.
        using var server = new ModbusTestServer();
        server.Start();
        server.SetHoldingRegister<ushort>(1, 42);
        var (device, source) = CreateSource(server, TimeSpan.FromHours(1));
        await using var sourceLifetime = source;
        var signals = new ConcurrentQueue<(bool HasPollTime, int? Counter)>();
        source.PollCompleted += () => signals.Enqueue((source.Diagnostics.Polling.LastPollTime is not null, device.Counter));

        // Act
        await source.StartAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => signals.Contains((true, 42)), message: "The initial load should signal with its values applied.");
    }

    [Fact]
    public async Task WhenAPollReadsNoData_ThenItIsSignaledWithTheLastPollTimeUnchanged()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        var (_, source) = CreateSource(server, TimeSpan.FromMilliseconds(100));
        await using var sourceLifetime = source;
        await source.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => source.Diagnostics.Polling.TotalPolls > 0, message: "The initial load should complete.");
        server.RejectAddress(ModbusAddressSpace.HoldingRegister, 1, exceptionCode: ModbusExceptionCode.ServerDeviceBusy);
        var failedRequests = source.Diagnostics.Polling.TotalFailedRequests;
        await AsyncTestHelpers.WaitUntilAsync(() => source.Diagnostics.Polling.TotalFailedRequests > failedRequests, message: "The polls should fail.");
        var signals = new ConcurrentQueue<(long TotalPolls, DateTimeOffset? LastPollTime)>();

        // Act
        source.PollCompleted += () => signals.Enqueue((source.Diagnostics.Polling.TotalPolls, source.Diagnostics.Polling.LastPollTime));
        await AsyncTestHelpers.WaitUntilAsync(() => signals.Select(signal => signal.TotalPolls).Distinct().Count() >= 3, message: "Every poll should signal.");

        // Assert
        Assert.NotNull(signals.First().LastPollTime);
        Assert.Single(signals.Select(signal => signal.LastPollTime).Distinct());
    }

    [Fact]
    public async Task WhenTheConnectionIsLost_ThenTheErrorAndTheLivenessAreSignaled()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        var (_, source) = CreateSource(server, TimeSpan.FromMilliseconds(100));
        await using var sourceLifetime = source;
        var signals = new ConcurrentQueue<(bool? IsOperational, bool HasError)>();
        source.Diagnostics.Changed += () => signals.Enqueue((source.Diagnostics.IsOperational, source.Diagnostics.LastError is not null));
        await source.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => signals.Contains((true, false)), message: "The connection should be signaled.");

        // Act
        server.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => signals.Contains((false, true)), message: "The lost connection should be signaled with its error.");
    }

    [Fact]
    public async Task WhenPollsComplete_ThenTheDiagnosticsDoNotSignalAChange()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        var (_, source) = CreateSource(server, TimeSpan.FromMilliseconds(100));
        await using var sourceLifetime = source;
        await source.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => source.Diagnostics.Polling.TotalPolls > 0, message: "The initial load should complete.");
        var changeCount = 0;
        var pollCount = 0;
        source.Diagnostics.Changed += () => Interlocked.Increment(ref changeCount);

        // Act
        source.PollCompleted += () => Interlocked.Increment(ref pollCount);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref pollCount) >= 3, message: "The polls should complete.");

        // Assert
        Assert.Equal(0, Volatile.Read(ref changeCount));
    }

    [Fact]
    public async Task WhenAPollCompletedHandlerThrows_ThenPollingAndTheOtherHandlersContinue()
    {
        // Arrange
        using var server = new ModbusTestServer();
        server.Start();
        var logger = new RecordingLogger();
        var (_, source) = CreateSource(server, TimeSpan.FromMilliseconds(100), logger);
        await using var sourceLifetime = source;
        var error = new InvalidOperationException("Test");
        var pollCount = 0;
        source.PollCompleted += () => throw error;
        source.PollCompleted += () => Interlocked.Increment(ref pollCount);

        // Act
        await source.StartAsync(CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => Volatile.Read(ref pollCount) >= 3, message: "The polls should continue.");

        // Assert
        Assert.True(source.Diagnostics.IsOperational);
        Assert.Null(source.Diagnostics.LastError);
        Assert.Contains(logger.Entries, entry => entry.Exception == error);
    }
}
