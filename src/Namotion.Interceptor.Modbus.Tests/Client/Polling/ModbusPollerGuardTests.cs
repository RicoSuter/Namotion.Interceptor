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

    // The guard Rated is scaled by RatedFactor, which Rated guards like every other mapping of the subject and its child.
    [InterceptorSubject]
    public partial class ScaledGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.NotZero(nameof(Rated));

        [ModbusRegister(0, ModbusDataType.U16, ScaleFactorProperty = nameof(RatedFactor))]
        public partial decimal? Rated { get; set; }

        [ModbusRegister(1, ModbusDataType.S16)]
        public partial short? RatedFactor { get; set; }

        [ModbusRegister(2, ModbusDataType.U16)]
        public partial int? Value { get; set; }

        public partial InheritingGuardChild? Child { get; set; }
    }

    // The guard Factor is also the scale factor of Scaled.
    [InterceptorSubject]
    public partial class ScaleFactorGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.NotZero(nameof(Factor));

        [ModbusRegister(0, ModbusDataType.S16)]
        public partial short? Factor { get; set; }

        [ModbusRegister(1, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Scaled { get; set; }

        [ModbusRegister(2, ModbusDataType.U16)]
        public partial int? Value { get; set; }

        public partial InheritingGuardChild? Child { get; set; }
    }

    [InterceptorSubject]
    public partial class StringGuardedSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(Id), 103);

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial ushort? Id { get; set; }

        [ModbusRegister(1, ModbusDataType.String, Length = 2)]
        public partial string? Serial { get; set; }

        [ModbusRegister(3, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    [InterceptorSubject]
    public partial class InheritingGuardChild
    {
        [ModbusRegister(3, ModbusDataType.U16)]
        public partial int? ChildValue { get; set; }
    }

    private static List<(string Name, object? Value)> ApplyEach(ModbusPoller poller)
    {
        var applied = new List<(string Name, object? Value)>();
        poller.ApplyChanges(applied, static (state, property, value) => state.Add((property.Name, value)));
        return applied;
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

    private static (ModbusPoller Poller, FakeRegisterReader Reader) CreateStringGuarded()
    {
        var subject = new StringGuardedSubject(ModbusPollerTests.CreateContext());
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        SetSerial(reader, 0x4142, 0x4344);
        reader.SetRegister(3, 5);
        return (ModbusPollerTests.CreatePoller(subject), reader);
    }

    private static void SetSerial(FakeRegisterReader reader, ushort first, ushort second)
    {
        reader.SetRegister(1, first);
        reader.SetRegister(2, second);
    }

    [Fact]
    public async Task WhenGuardFailsOnAString_ThenItKeepsItsLastValueAndIsNotUpdatedFromTheFailingCycle()
    {
        // Arrange (a restarting device answers zeros)
        var (poller, reader) = CreateStringGuarded();
        var firstCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        SetSerial(reader, 0, 0);

        // Act
        var failingCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal("ABCD", firstCycle[nameof(StringGuardedSubject.Serial)]);
        Assert.Equal((ushort)0, failingCycle[nameof(StringGuardedSubject.Id)]);
        Assert.Null(failingCycle[nameof(StringGuardedSubject.Value)]);
        Assert.False(failingCycle.ContainsKey(nameof(StringGuardedSubject.Serial)));
    }

    [Theory]
    [InlineData((ushort)0x4345, "ABCE")]
    [InlineData((ushort)0x4344, null)]
    public async Task WhenGuardPassesAgain_ThenAStringIsAppliedOnlyWhenItChanged(ushort secondRegister, string? expectedSerial)
    {
        // Arrange
        var (poller, reader) = CreateStringGuarded();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        SetSerial(reader, 0, 0);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 103);
        SetSerial(reader, 0x4142, secondRegister);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal(5, applied[nameof(StringGuardedSubject.Value)]);
        Assert.Equal(expectedSerial, applied.GetValueOrDefault(nameof(StringGuardedSubject.Serial)));
        Assert.Equal(expectedSerial is not null, applied.ContainsKey(nameof(StringGuardedSubject.Serial)));
    }

    [Fact]
    public async Task WhenAStringIsWrittenLocallyWhileTheGuardFails_ThenItIsNotNullAndTheDeviceValueIsAppliedOnceTheGuardPasses()
    {
        // Arrange
        var (poller, reader) = CreateStringGuarded();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        poller.RequestReapply(poller.Bindings.Single(binding => binding.Property.Name == nameof(StringGuardedSubject.Serial)).Property);

        // Act
        var failingCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 103);
        var passingCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Empty(failingCycle);
        Assert.Equal("ABCD", passingCycle[nameof(StringGuardedSubject.Serial)]);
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
    public async Task WhenAGuardedValueIsWrittenLocallyWhileTheGuardFails_ThenNullIsAppliedAgain()
    {
        // Arrange
        var (poller, reader, _) = CreateGuarded();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        poller.RequestReapply(poller.Bindings.Single(binding => binding.Property.Name == nameof(GuardedSubject.Value)).Property);

        // Act
        var applied = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Single(applied);
        Assert.Null(applied[nameof(GuardedSubject.Value)]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(3)]
    public async Task WhenAGuardedValueIsWrittenLocallyWhileTheFailedGuardIsNotRead_ThenNullIsAppliedAgain(int? maximumUnreadCycles)
    {
        // Arrange (the guard is read in a request of its own)
        var poller = ModbusPollerTests.CreatePoller(new SeparateGuardSubject(ModbusPollerTests.CreateContext()), maximumUnreadCycles);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(10, 5);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(0, exceptionCode: 6);
        poller.RequestReapply(poller.Bindings.Single(binding => binding.Property.Name == nameof(SeparateGuardSubject.Value)).Property);

        // Act
        var writtenCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        var laterCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Null(Assert.Single(writtenCycle, pair => pair.Key == nameof(SeparateGuardSubject.Value)).Value);
        Assert.DoesNotContain(nameof(SeparateGuardSubject.Value), laterCycle.Keys);
    }

    [Fact]
    public async Task WhenGuardFailsOnANonNullableProperty_ThenItKeepsItsLastValue()
    {
        // Arrange
        var subject = new NonNullableGuardedSubject(ModbusPollerTests.CreateContext());
        var poller = ModbusPollerTests.CreatePoller(subject);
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
        var poller = ModbusPollerTests.CreatePoller(subject);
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
        var poller = ModbusPollerTests.CreatePoller(subject);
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
        var poller = ModbusPollerTests.CreatePoller(subject);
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

    [Fact]
    public async Task WhenTheScaleFactorOfAGuardIsRejected_ThenEveryTransitiveDependentIsUnavailableAndNullOnce()
    {
        // Arrange
        var subject = new ScaledGuardSubject(ModbusPollerTests.CreateContext());
        subject.Child = new InheritingGuardChild();
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var poller = ModbusPollerTests.CreatePoller(bindings, 0, metrics, NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 150);
        reader.SetRegister(1, 2);
        reader.SetRegister(2, 5);
        reader.SetRegister(3, 7);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(1);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var rejectedCycle = ApplyEach(poller);
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);
        var nextCycle = ApplyEach(poller);

        // Assert
        Assert.Equal(
            [nameof(InheritingGuardChild.ChildValue), nameof(ScaledGuardSubject.Rated), nameof(ScaledGuardSubject.RatedFactor), nameof(ScaledGuardSubject.Value)],
            rejectedCycle.Select(pair => pair.Name).Order());
        Assert.All(rejectedCycle, pair => Assert.Null(pair.Value));
        Assert.All(bindings, binding => Assert.True(binding.IsUnavailable));
        Assert.Empty(nextCycle);
        Assert.Empty(reader.Requests);
        Assert.Equal(4, metrics.UnavailablePropertyCount);
    }

    [Fact]
    public async Task WhenAGuardThatIsAlsoAScaleFactorIsRejected_ThenEveryDependentIsUnavailableAndNullOnce()
    {
        // Arrange
        var subject = new ScaleFactorGuardSubject(ModbusPollerTests.CreateContext());
        subject.Child = new InheritingGuardChild();
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var poller = ModbusPollerTests.CreatePoller(bindings, 0, metrics, NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, unchecked((ushort)-1));
        reader.SetRegister(1, 123);
        reader.SetRegister(2, 5);
        reader.SetRegister(3, 7);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(0);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var rejectedCycle = ApplyEach(poller);
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);
        var nextCycle = ApplyEach(poller);

        // Assert
        Assert.Equal(
            [nameof(InheritingGuardChild.ChildValue), nameof(ScaleFactorGuardSubject.Factor), nameof(ScaleFactorGuardSubject.Scaled), nameof(ScaleFactorGuardSubject.Value)],
            rejectedCycle.Select(pair => pair.Name).Order());
        Assert.All(rejectedCycle, pair => Assert.Null(pair.Value));
        Assert.All(bindings, binding => Assert.True(binding.IsUnavailable));
        Assert.Empty(nextCycle);
        Assert.Empty(reader.Requests);
        Assert.Equal(4, metrics.UnavailablePropertyCount);
    }
}
