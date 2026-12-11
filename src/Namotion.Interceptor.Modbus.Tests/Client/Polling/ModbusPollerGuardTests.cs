using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Client.Polling;
using Namotion.Interceptor.Modbus.Mapping;
using Namotion.Interceptor.Modbus.Tests.Testing;

namespace Namotion.Interceptor.Modbus.Tests.Client.Polling;

public partial class ModbusPollerGuardTests
{
    [InterceptorSubject]
    public partial class GuardedSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(Id), 103);

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial ushort? Id { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Value { get; set; }

        [ModbusRegister(2, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Scaled { get; set; }

        [ModbusRegister(3, ModbusDataType.S16)]
        public partial short? Factor { get; set; }
    }

    [InterceptorSubject]
    public partial class NotZeroGuardedSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.NotZero(nameof(Rated));

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? Rated { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class NonNullableGuardedSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(Id), 103);

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial ushort? Id { get; set; }

        [ModbusRegister(1, ModbusDataType.U16)]
        public partial int Count { get; set; }
    }

    [InterceptorSubject]
    public partial class SeparateGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(Id), 103);

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial ushort? Id { get; set; }

        [ModbusRegister(10, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    private static (ModbusPoller Poller, FakeRegisterReader Reader, ModbusPollingMetrics Metrics) CreateGuarded()
    {
        var subject = new GuardedSubject(ModbusPollerTests.CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(1, 5);
        reader.SetRegister(2, 123);
        reader.SetRegister(3, unchecked((ushort)-1));
        return (ModbusPollerTests.CreatePoller(bindings, 0, metrics, NullLogger.Instance), reader, metrics);
    }

    [Fact]
    public async Task WhenEqualGuardFails_ThenGuardedValuesAreNullAndTheGuardIsApplied()
    {
        // Arrange
        var (poller, reader, _) = CreateGuarded();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal((ushort)0, applied[nameof(GuardedSubject.Id)]);
        Assert.Null(applied[nameof(GuardedSubject.Value)]);
        Assert.Null(applied[nameof(GuardedSubject.Scaled)]);
        Assert.Null(applied[nameof(GuardedSubject.Factor)]);
        Assert.Equal(4, applied.Count);
    }

    [Fact]
    public async Task WhenGuardKeepsFailing_ThenNullIsAppliedOnlyOnce()
    {
        // Arrange (the guarded values change while the guard fails, which must stay hidden)
        var (poller, reader, _) = CreateGuarded();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        var firstFailingCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(1, 6);
        reader.SetRegister(2, 124);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Null(firstFailingCycle[nameof(GuardedSubject.Value)]);
        Assert.Null(firstFailingCycle[nameof(GuardedSubject.Scaled)]);
        Assert.Empty(applied);
    }

    [Fact]
    public async Task WhenGuardFailsOnANonNullableProperty_ThenItKeepsItsLastValue()
    {
        // Arrange
        var subject = new NonNullableGuardedSubject(ModbusPollerTests.CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = ModbusPollerTests.CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(1, 5);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        reader.SetRegister(1, 6);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal((ushort)0, Assert.Single(applied, pair => pair.Key == nameof(NonNullableGuardedSubject.Id)).Value);
        Assert.Single(applied);
    }

    [Fact]
    public async Task WhenGuardPassesAgain_ThenUnchangedValuesAreAppliedAgain()
    {
        // Arrange
        var (poller, reader, _) = CreateGuarded();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 103);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal((ushort)103, applied[nameof(GuardedSubject.Id)]);
        Assert.Equal(5, applied[nameof(GuardedSubject.Value)]);
        Assert.Equal(12.3m, applied[nameof(GuardedSubject.Scaled)]);
        Assert.Equal((short)-1, applied[nameof(GuardedSubject.Factor)]);
        Assert.Equal(4, applied.Count);
    }

    [Fact]
    public async Task WhenNotZeroGuardFails_ThenTheGuardItselfIsNullToo()
    {
        // Arrange
        var subject = new NotZeroGuardedSubject(ModbusPollerTests.CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = ModbusPollerTests.CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 15000);
        reader.SetRegister(1, 5);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Null(applied[nameof(NotZeroGuardedSubject.Rated)]);
        Assert.Null(applied[nameof(NotZeroGuardedSubject.Value)]);
        Assert.Equal(2, applied.Count);
    }

    [Fact]
    public async Task WhenNotZeroGuardPassesAgain_ThenTheGuardIsAppliedAgain()
    {
        // Arrange
        var subject = new NotZeroGuardedSubject(ModbusPollerTests.CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = ModbusPollerTests.CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 15000);
        reader.SetRegister(1, 5);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 15000);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal(15000, applied[nameof(NotZeroGuardedSubject.Rated)]);
        Assert.Equal(5, applied[nameof(NotZeroGuardedSubject.Value)]);
        Assert.Equal(2, applied.Count);
    }

    [Fact]
    public async Task WhenGuardReadFailsTransiently_ThenGuardedValuesKeepTheirLastValue()
    {
        // Arrange (the guard is read in a request of its own)
        var subject = new SeparateGuardSubject(ModbusPollerTests.CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = ModbusPollerTests.CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(10, 5);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(10, 6);
        reader.Reject(0, exceptionCode: 6);

        // Act
        var failedCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Accept(0);
        var recoveredCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal(2, poller.Batches.Count);
        Assert.Empty(failedCycle);
        Assert.Equal(6, Assert.Single(recoveredCycle, pair => pair.Key == nameof(SeparateGuardSubject.Value)).Value);
    }

    [Fact]
    public async Task WhenGuardIsRejected_ThenGuardedValuesBecomeUnavailableAndNull()
    {
        // Arrange
        var (poller, reader, metrics) = CreateGuarded();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        var requestCountBefore = poller.RequestCount;
        reader.Reject(0);

        // Act
        var rejectedCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Requests.Clear();
        var nextCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Null(rejectedCycle[nameof(GuardedSubject.Id)]);
        Assert.Null(rejectedCycle[nameof(GuardedSubject.Value)]);
        Assert.Null(rejectedCycle[nameof(GuardedSubject.Scaled)]);
        Assert.Null(rejectedCycle[nameof(GuardedSubject.Factor)]);
        Assert.Equal(4, rejectedCycle.Count);
        Assert.Empty(nextCycle);
        Assert.Empty(reader.Requests);
        Assert.Equal(1, requestCountBefore);
        Assert.Equal(0, poller.RequestCount);
        Assert.Equal(4, metrics.UnavailablePropertyCount);
    }
}
