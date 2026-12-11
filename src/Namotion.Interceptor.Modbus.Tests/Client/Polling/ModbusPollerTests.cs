using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Client.Polling;
using Namotion.Interceptor.Modbus.Mapping;
using Namotion.Interceptor.Modbus.Tests.Testing;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Interceptor.Modbus.Tests.Client.Polling;

public partial class ModbusPollerTests
{
    [InterceptorSubject]
    public partial class PollerSubject
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? First { get; set; }

        [ModbusRegister(1, ModbusDataType.S16, Scale = 0.1)]
        public partial decimal? Second { get; set; }

        [ModbusRegister(2, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Scaled { get; set; }

        [ModbusRegister(3, ModbusDataType.S16)]
        public partial short? Factor { get; set; }

        [ModbusRegister(0, ModbusDataType.Boolean, AddressSpace = ModbusAddressSpace.Coil)]
        public partial bool? Pump { get; set; }
    }

    [InterceptorSubject]
    public partial class GapSubject
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? First { get; set; }

        [ModbusRegister(2, ModbusDataType.U16)]
        public partial int? Second { get; set; }
    }

    [InterceptorSubject]
    public partial class SeparateScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.S16)]
        public partial short? Factor { get; set; }

        [ModbusRegister(10, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Scaled { get; set; }
    }

    [InterceptorSubject]
    public partial class NotAvailableScaleFactorSubject
    {
        [ModbusRegister(0, ModbusDataType.S16, NotAvailableValue = ModbusNotAvailableValue.SignedMinimum)]
        public partial short? Factor { get; set; }

        [ModbusRegister(1, ModbusDataType.U16, ScaleFactorProperty = nameof(Factor))]
        public partial decimal? Scaled { get; set; }
    }

    [InterceptorSubject]
    public partial class RangeSubject
    {
        [ModbusRegister(0, ModbusDataType.U16, Scale = 0.01, Minimum = 0, Maximum = 1)]
        public partial decimal? Level { get; set; }
    }

    [InterceptorSubject]
    public partial class LongStringSubject
    {
        [ModbusRegister(0, ModbusDataType.String, Length = LongStringLength)]
        public partial string? Text { get; set; }

        [ModbusRegister(LongStringLength, ModbusDataType.U16)]
        public partial int? After { get; set; }
    }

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
    public partial class SeparateGuardSubject : IModbusGuardProvider
    {
        public ModbusGuard? Guard => ModbusGuard.Equal(nameof(Id), 103);

        [ModbusRegister(0, ModbusDataType.U16)]
        public partial ushort? Id { get; set; }

        [ModbusRegister(10, ModbusDataType.U16)]
        public partial int? Value { get; set; }
    }

    private const int LongStringLength = 150;

    private static readonly (byte, ModbusAddressSpace, int, int) FirstChunk = (1, ModbusAddressSpace.HoldingRegister, 0, 125);
    private static readonly (byte, ModbusAddressSpace, int, int) SecondChunk = (1, ModbusAddressSpace.HoldingRegister, 125, 25);
    private static readonly (byte, ModbusAddressSpace, int, int) AfterRequest = (1, ModbusAddressSpace.HoldingRegister, LongStringLength, 1);

    private static IInterceptorSubjectContext CreateContext()
        => InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithLifecycle();

    private static (ModbusPoller Poller, FakeRegisterReader Reader, ModbusPollingMetrics Metrics) Create(ILogger? logger = null)
    {
        var subject = new PollerSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 42);
        reader.SetRegister(1, 215);
        reader.SetRegister(2, 123);
        reader.SetRegister(3, unchecked((ushort)-1));
        reader.SetBit(0, true);
        return (CreatePoller(bindings, 0, metrics, logger ?? NullLogger.Instance), reader, metrics);
    }

    private static ModbusPoller CreatePoller(
        List<ModbusRegisterBinding> bindings, int maximumRegisterGap, ModbusPollingMetrics metrics, ILogger logger)
    {
        var source = Mock.Of<ISubjectSource>();
        foreach (var binding in bindings)
        {
            Assert.True(binding.Property.SetSource(source));
        }

        return new ModbusPoller(bindings, maximumRegisterGap, source, metrics, logger);
    }

    private static (ModbusPoller Poller, FakeRegisterReader Reader, ModbusPollingMetrics Metrics) CreateGuarded()
    {
        var subject = new GuardedSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(1, 5);
        reader.SetRegister(2, 123);
        reader.SetRegister(3, unchecked((ushort)-1));
        return (CreatePoller(bindings, 0, metrics, NullLogger.Instance), reader, metrics);
    }

    private static (ModbusPoller Poller, FakeRegisterReader Reader) CreateSeparateScaleFactor()
    {
        var subject = new SeparateScaleFactorSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, unchecked((ushort)-1));
        reader.SetRegister(10, 123);
        return (CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance), reader);
    }

    private static async Task<Dictionary<string, object?>> ReadAndApplyAsync(ModbusPoller poller, FakeRegisterReader reader)
    {
        await poller.ReadAsync(reader, CancellationToken.None);
        return Apply(poller);
    }

    private static Dictionary<string, object?> Apply(ModbusPoller poller)
    {
        var applied = new Dictionary<string, object?>();
        poller.ApplyChanges(applied, static (state, property, value) => state[property.Name] = value);
        return applied;
    }

    [Fact]
    public async Task WhenPropertyIsReleased_ThenItsValueIsNoLongerApplied()
    {
        // Arrange
        var (poller, reader, _) = Create();
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        var first = poller.Bindings.Single(binding => binding.Property.Name == nameof(PollerSubject.First)).Property;
        Assert.True(first.TryGetSource(out var source));
        Assert.True(first.RemoveSource(source));
        reader.SetRegister(0, 43);
        reader.SetRegister(1, 216);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(21.6m, Assert.Single(applied).Value);
    }

    [Fact]
    public async Task WhenFirstCycleCompletes_ThenAllValuesAreApplied()
    {
        // Arrange
        var (poller, reader, _) = Create();

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(42, applied["First"]);
        Assert.Equal(21.5m, applied["Second"]);
        Assert.Equal(12.3m, applied["Scaled"]);
        Assert.Equal((short)-1, applied["Factor"]);
        Assert.True(Assert.IsType<bool>(applied["Pump"]));
    }

    [Fact]
    public async Task WhenRawValuesAreUnchanged_ThenNothingIsApplied()
    {
        // Arrange
        var (poller, reader, _) = Create();
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Empty(applied);
    }

    [Fact]
    public async Task WhenOneRegisterChanges_ThenOnlyThatPropertyIsApplied()
    {
        // Arrange
        var (poller, reader, _) = Create();
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        reader.SetRegister(0, 43);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(43, Assert.Single(applied).Value);
    }

    [Fact]
    public async Task WhenScaleFactorChanges_ThenDependentIsReapplied()
    {
        // Arrange
        var (poller, reader, _) = Create();
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        reader.SetRegister(3, unchecked((ushort)-2));

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(1.23m, applied["Scaled"]);
        Assert.Equal((short)-2, applied["Factor"]);
        Assert.Equal(2, applied.Count);
    }

    [Fact]
    public async Task WhenScaleFactorChangesWhileDependentReadFails_ThenDependentIsReappliedOnItsNextRead()
    {
        // Arrange
        var subject = new SeparateScaleFactorSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, unchecked((ushort)-1));
        reader.SetRegister(10, 123);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);

        reader.Reject(10, exceptionCode: 6);
        reader.SetRegister(0, unchecked((ushort)-2));
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        reader.Accept(10);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.False(failedCycle.ContainsKey("Scaled"));
        Assert.Equal(1.23m, Assert.Single(applied).Value);
    }

    [Fact]
    public async Task WhenScaleFactorIsNotAvailable_ThenDependentIsNotUpdatedUntilItIsAvailableAgain()
    {
        // Arrange
        var subject = new NotAvailableScaleFactorSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, unchecked((ushort)-1));
        reader.SetRegister(1, 123);
        await poller.ReadAsync(reader, CancellationToken.None);
        var availableCycle = Apply(poller);
        reader.SetRegister(0, 0x8000);
        reader.SetRegister(1, 124);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var notAvailableCycle = Apply(poller);
        reader.SetRegister(0, unchecked((ushort)-1));
        await poller.ReadAsync(reader, CancellationToken.None);
        var availableAgainCycle = Apply(poller);

        // Assert
        Assert.Equal(12.3m, availableCycle["Scaled"]);
        Assert.Null(Assert.Single(notAvailableCycle, pair => pair.Key == "Factor").Value);
        Assert.False(notAvailableCycle.ContainsKey("Scaled"));
        Assert.Equal(12.4m, availableAgainCycle["Scaled"]);
    }

    [Fact]
    public async Task WhenValueIsOutsideRange_ThenNullIsAppliedOnceUntilTheRawValueChanges()
    {
        // Arrange
        var subject = new RangeSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 120);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var outOfRangeCycle = Apply(poller);
        await poller.ReadAsync(reader, CancellationToken.None);
        var unchangedCycle = Apply(poller);
        reader.SetRegister(0, 100);
        await poller.ReadAsync(reader, CancellationToken.None);
        var inRangeCycle = Apply(poller);

        // Assert
        Assert.Null(Assert.Single(outOfRangeCycle).Value);
        Assert.Empty(unchangedCycle);
        Assert.Equal(1.00m, Assert.Single(inRangeCycle).Value);
    }

    [Fact]
    public async Task WhenConversionFails_ThenOtherValuesAreStillApplied()
    {
        // Arrange (a scale factor exponent of 29 is outside the decimal range)
        var (poller, reader, _) = Create();
        reader.SetRegister(3, 29);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.False(applied.ContainsKey("Scaled"));
        Assert.Equal((short)29, applied["Factor"]);
        Assert.Equal(42, applied["First"]);
    }

    [Fact]
    public async Task WhenScaleFactorBecomesValidAfterConversionFailure_ThenUnchangedDependentIsApplied()
    {
        // Arrange
        var (poller, reader, _) = Create();
        reader.SetRegister(3, 29);
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        reader.SetRegister(3, unchecked((ushort)-1));

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.False(failedCycle.ContainsKey("Scaled"));
        Assert.Equal(12.3m, applied["Scaled"]);
    }

    [Fact]
    public async Task WhenPlanIsRebuiltWhileSingleMappingBatchStillFails_ThenItsWarningIsNotLoggedAgain()
    {
        // Arrange (the rejected holding register rebuilds the plan at the end of the first cycle)
        var subject = new PollerSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var logger = new RecordingLogger();
        var poller = CreatePoller(bindings, 0, new ModbusPollingMetrics(), logger);
        var reader = new FakeRegisterReader();
        reader.Reject(1);
        reader.Reject(0, ModbusAddressSpace.Coil, exceptionCode: 6);
        var batchesBeforeReplan = poller.Batches;

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        await poller.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.NotSame(batchesBeforeReplan, poller.Batches);
        Assert.Single(logger.Warnings, warning => warning.Contains(nameof(PollerSubject.Pump)));
    }

    [Fact]
    public async Task WhenReapplyIsRequested_ThenUnchangedValueIsApplied()
    {
        // Arrange
        var (poller, reader, _) = Create();
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        poller.RequestReapply(poller.Bindings.Single(binding => binding.Property.Name == "First").Property);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(42, Assert.Single(applied).Value);
    }

    [Fact]
    public async Task WhenBatchIsRejected_ThenMappingsAreReadOneByOneAndTheRejectedOneIsDropped()
    {
        // Arrange
        var (poller, reader, metrics) = Create();
        reader.Reject(1);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.True(applied.ContainsKey("Second"));
        Assert.Null(applied["Second"]);
        Assert.Equal(42, applied["First"]);
        Assert.Equal(12.3m, applied["Scaled"]);
        Assert.Equal(1, metrics.UnavailablePropertyCount);
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.DoesNotContain(reader.Requests, request =>
            request.AddressSpace == ModbusAddressSpace.HoldingRegister && request.Address <= 1 && request.Address + request.Count > 1);
    }

    [Fact]
    public async Task WhenSingleMappingBatchIsRejected_ThenItIsMarkedUnavailableAndOthersContinue()
    {
        // Arrange
        var (poller, reader, metrics) = Create();
        reader.Reject(0, ModbusAddressSpace.Coil);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.True(applied.ContainsKey("Pump"));
        Assert.Null(applied["Pump"]);
        Assert.Equal(42, applied["First"]);
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.Equal(1, metrics.UnavailablePropertyCount);
        Assert.Equal(1, metrics.BatchCount);
        Assert.DoesNotContain(reader.Requests, request => request.AddressSpace == ModbusAddressSpace.Coil);
    }

    [Fact]
    public async Task WhenMappingBecomesUnavailable_ThenNullIsAppliedOnlyOnce()
    {
        // Arrange
        var (poller, reader, _) = Create();
        reader.Reject(0, ModbusAddressSpace.Coil);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var secondCycle = Apply(poller);

        // Assert
        Assert.False(secondCycle.ContainsKey("Pump"));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(10)]
    [InlineData(11)]
    public async Task WhenMultiMappingBatchFailsWithTransientCode_ThenItIsSkippedAndReadAsOneRequestAgain(int exceptionCode)
    {
        // Arrange
        var logger = new RecordingLogger();
        var (poller, reader, metrics) = Create(logger);
        reader.Reject(1, exceptionCode: exceptionCode);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        var failedCycleRequests = reader.Requests.ToArray();
        reader.Accept(1);
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);
        var recoveredCycle = Apply(poller);

        // Assert
        Assert.Equal("Pump", Assert.Single(failedCycle).Key);
        Assert.Equal(4, failedCycleRequests.Length);
        Assert.Contains(((byte)1, ModbusAddressSpace.HoldingRegister, 0, 4), reader.Requests);
        Assert.Equal(2, reader.Requests.Count);
        Assert.Equal(21.5m, recoveredCycle["Second"]);
        Assert.Equal(42, recoveredCycle["First"]);
        Assert.Equal(2, metrics.TotalFailedRequests);
        Assert.Equal(2, metrics.BatchCount);
        Assert.Equal(0, metrics.UnavailablePropertyCount);
        Assert.Single(logger.Warnings);
    }

    [Fact]
    public async Task WhenMappingFailsWithTransientCodeWhileReadIndividually_ThenItIsNotMarkedUnavailable()
    {
        // Arrange (the gap register splits the batch, then the device is busy for Second)
        var subject = new GapSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var poller = CreatePoller(bindings, maximumRegisterGap: 1, metrics, NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 5);
        reader.SetRegister(2, 6);
        reader.Reject(1);
        reader.Reject(2, exceptionCode: 6);
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        reader.Accept(2);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var recoveredCycle = Apply(poller);

        // Assert
        Assert.Equal(5, Assert.Single(failedCycle).Value);
        Assert.Equal(6, Assert.Single(recoveredCycle).Value);
        Assert.Equal(0, metrics.UnavailablePropertyCount);
        Assert.Equal(2, metrics.BatchCount);
    }

    [Fact]
    public async Task WhenSingleMappingBatchFailsWithTransientCode_ThenItIsCountedAndAppliedOnceDeviceAnswers()
    {
        // Arrange
        var (poller, reader, metrics) = Create();
        reader.Reject(0, ModbusAddressSpace.Coil, exceptionCode: 6);
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        reader.Accept(0, ModbusAddressSpace.Coil);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var recoveredCycle = Apply(poller);

        // Assert
        Assert.False(failedCycle.ContainsKey("Pump"));
        Assert.True(Assert.IsType<bool>(Assert.Single(recoveredCycle).Value));
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.Equal(0, metrics.UnavailablePropertyCount);
    }

    [Fact]
    public async Task WhenConnectionFails_ThenExceptionPropagates()
    {
        // Arrange
        var (poller, reader, _) = Create();
        reader.ConnectionFailure = new IOException("Connection reset");

        // Act & Assert
        await Assert.ThrowsAsync<IOException>(() => poller.ReadAsync(reader, CancellationToken.None));
    }

    [Fact]
    public async Task WhenConnectionFailsWhileReadingIndividually_ThenExceptionPropagatesAndNothingIsMarkedUnavailable()
    {
        // Arrange (request 0 is the rejected holding batch, request 1 reads First, request 2 reads Second)
        var (poller, reader, metrics) = Create();
        reader.Reject(1);
        reader.ConnectionFailure = new IOException("Connection reset");
        reader.ConnectionFailureFromRequest = 2;

        // Act & Assert
        await Assert.ThrowsAsync<IOException>(() => poller.ReadAsync(reader, CancellationToken.None));
        Assert.Equal(0, metrics.UnavailablePropertyCount);
    }

    [Fact]
    public async Task WhenGapAddressIsRejected_ThenLaterCyclesReadTheMappingsSeparately()
    {
        // Arrange
        var subject = new GapSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var poller = CreatePoller(bindings, maximumRegisterGap: 1, metrics, NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 5);
        reader.SetRegister(2, 6);
        reader.Reject(1);
        await poller.ReadAsync(reader, CancellationToken.None);
        var firstCycle = Apply(poller);
        reader.Requests.Clear();

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal(5, firstCycle["First"]);
        Assert.Equal(6, firstCycle["Second"]);
        Assert.Equal(2, reader.Requests.Count);
        Assert.All(reader.Requests, request => Assert.Equal(1, request.Count));
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.Equal(2, metrics.BatchCount);
        Assert.Equal(0, metrics.UnavailablePropertyCount);
    }

    [Fact]
    public async Task WhenCycleCompletes_ThenMetricsAreRecorded()
    {
        // Arrange
        var (poller, reader, metrics) = Create();

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal(1, metrics.TotalPolls);
        Assert.NotNull(metrics.LastPollTime);
        Assert.Equal(2, metrics.BatchCount);
    }

    [Fact]
    public async Task WhenEveryRequestFailsTransiently_ThenLastPollTimeOnlyAdvancesWithACycleThatReadData()
    {
        // Arrange
        var (poller, reader, metrics) = Create();
        reader.Reject(0, exceptionCode: 6);
        reader.Reject(0, ModbusAddressSpace.Coil, exceptionCode: 6);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var firstFailedCycleTime = metrics.LastPollTime;
        reader.Accept(0, ModbusAddressSpace.Coil);
        await poller.ReadAsync(reader, CancellationToken.None);
        var partialCycleTime = metrics.LastPollTime;
        reader.Reject(0, ModbusAddressSpace.Coil, exceptionCode: 6);
        await poller.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Null(firstFailedCycleTime);
        Assert.NotNull(partialCycleTime);
        Assert.Equal(partialCycleTime, metrics.LastPollTime);
        Assert.NotNull(metrics.LastPollDuration);
        Assert.Equal(3, metrics.TotalPolls);
    }

    [Fact]
    public async Task WhenMetricsAreReset_ThenCountersAreClearedAndGaugesAreKept()
    {
        // Arrange
        var (poller, reader, metrics) = Create();
        reader.Reject(0, ModbusAddressSpace.Coil, exceptionCode: 6);
        await poller.ReadAsync(reader, CancellationToken.None);

        // Act
        metrics.Reset();

        // Assert
        Assert.Equal(0, metrics.TotalPolls);
        Assert.Equal(0, metrics.TotalFailedRequests);
        Assert.Equal(2, metrics.BatchCount);
        Assert.NotNull(metrics.LastPollTime);
        Assert.NotNull(metrics.LastPollDuration);
    }

    private static (ModbusPoller Poller, FakeRegisterReader Reader, ModbusPollingMetrics Metrics) CreateLongString(string text, ILogger? logger = null)
    {
        var subject = new LongStringSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var metrics = new ModbusPollingMetrics();
        var reader = new FakeRegisterReader();
        SetLongString(reader, text);
        reader.SetRegister(LongStringLength, 7);
        return (CreatePoller(bindings, 0, metrics, logger ?? NullLogger.Instance), reader, metrics);
    }

    // Two characters per register, padded with NUL like a device would.
    private static void SetLongString(FakeRegisterReader reader, string text)
    {
        for (var register = 0; register < LongStringLength; register++)
        {
            var high = register * 2 < text.Length ? text[register * 2] : '\0';
            var low = register * 2 + 1 < text.Length ? text[register * 2 + 1] : '\0';
            reader.SetRegister(register, (ushort)((high << 8) | low));
        }
    }

    [Fact]
    public async Task WhenLongStringIsReadForTheFirstTime_ThenItIsConfirmedByASecondReadAndApplied()
    {
        // Arrange
        var text = new string('A', 300);
        var (poller, reader, metrics) = CreateLongString(text);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(text, applied[nameof(LongStringSubject.Text)]);
        Assert.Equal(7, applied[nameof(LongStringSubject.After)]);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, SecondChunk, AfterRequest }, reader.Requests);
        Assert.Equal(3, metrics.BatchCount);
    }

    [Fact]
    public async Task WhenLongStringIsUnchanged_ThenItIsReadOnceAndNothingIsApplied()
    {
        // Arrange
        var (poller, reader, _) = CreateLongString("Unchanged");
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        reader.Requests.Clear();

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Empty(applied);
        Assert.Equal(new[] { FirstChunk, SecondChunk, AfterRequest }, reader.Requests);
    }

    [Fact]
    public async Task WhenLongStringChangesAndBothReadsAgree_ThenTheNewValueIsApplied()
    {
        // Arrange
        var (poller, reader, _) = CreateLongString(new string('A', 300));
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        var changed = new string('A', 260) + "Changed in the second request";
        SetLongString(reader, changed);
        reader.Requests.Clear();

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(changed, Assert.Single(applied).Value);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, SecondChunk, AfterRequest }, reader.Requests);
    }

    [Fact]
    public async Task WhenLongStringChangesDuringItsFirstRead_ThenThePreviousValueIsKeptAndTheNextCycleReadsAFullPairAgain()
    {
        // Arrange (the device switches to the new value after answering the first request, so the first read is torn)
        var previous = new string('A', 300);
        var next = new string('B', 300);
        var (poller, reader, _) = CreateLongString(previous);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        reader.Requests.Clear();
        reader.RequestReceived = index =>
        {
            if (index == 1)
            {
                SetLongString(reader, next);
            }
        };

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var tornCycle = Apply(poller);
        var tornCycleRequests = reader.Requests.ToArray();
        reader.RequestReceived = null;
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);
        var nextCycle = Apply(poller);

        // Assert
        Assert.Empty(tornCycle);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, AfterRequest }, tornCycleRequests);
        Assert.Equal(next, Assert.Single(nextCycle).Value);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, SecondChunk, AfterRequest }, reader.Requests);
    }

    [Fact]
    public async Task WhenConnectionIsLostInTheMiddleOfALongStringRead_ThenTheExceptionPropagatesAndTheLastValueIsKept()
    {
        // Arrange (the poller is discarded after a lost connection: a reconnect creates fresh bindings, so only the
        // applied value and the last raw value must survive)
        var previous = new string('A', 300);
        var (poller, reader, _) = CreateLongString(previous);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        var binding = poller.Bindings.Single(binding => binding.Property.Name == nameof(LongStringSubject.Text));
        var lastRaw = binding.LastRaw.ToArray();
        SetLongString(reader, new string('B', 300));
        reader.Requests.Clear();
        reader.ConnectionFailure = new IOException("Connection lost.");
        reader.ConnectionFailureFromRequest = 1;

        // Act
        await Assert.ThrowsAsync<IOException>(() => poller.ReadAsync(reader, CancellationToken.None));
        var applied = Apply(poller);

        // Assert
        Assert.Empty(applied);
        Assert.Equal(new[] { FirstChunk, SecondChunk }, reader.Requests);
        Assert.True(binding.HasLast);
        Assert.Equal(lastRaw, binding.LastRaw);
    }

    [Fact]
    public async Task WhenReapplyIsRequestedForAnUnchangedLongString_ThenItIsAppliedAgain()
    {
        // Arrange
        var text = new string('A', 300);
        var (poller, reader, _) = CreateLongString(text);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        poller.RequestReapply(poller.Bindings.Single(binding => binding.Property.Name == nameof(LongStringSubject.Text)).Property);
        reader.Requests.Clear();

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);

        // Assert
        Assert.Equal(text, Assert.Single(applied).Value);
        Assert.Equal(new[] { FirstChunk, SecondChunk, AfterRequest }, reader.Requests);
    }

    [Fact]
    public async Task WhenRequestOfLongStringFailsTransiently_ThenTheLogNamesTheFailedRequest()
    {
        // Arrange
        var logger = new RecordingLogger();
        var (poller, reader, _) = CreateLongString("Text", logger);
        reader.Reject(130, exceptionCode: 6);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        reader.Accept(130);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);

        // Assert
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("read of 25 HoldingRegister from 125 (unit 1, first mapping Text)", warning);
        var information = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Information).Message;
        Assert.Contains("read of 25 HoldingRegister from 125 (unit 1) succeeds again", information);
    }

    [Fact]
    public async Task WhenRequestOfLongStringIsRejected_ThenItIsMarkedUnavailableAndOthersContinue()
    {
        // Arrange
        var (poller, reader, metrics) = CreateLongString("Text");
        reader.Reject(130);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var applied = Apply(poller);
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);

        // Assert
        Assert.Equal(7, applied["After"]);
        Assert.Null(applied[nameof(LongStringSubject.Text)]);
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.Equal(1, metrics.UnavailablePropertyCount);
        Assert.Equal(1, metrics.BatchCount);
        Assert.Equal(new[] { AfterRequest }, reader.Requests);
    }

    [Fact]
    public async Task WhenRequestOfLongStringFailsTransiently_ThenItIsSkippedForThatCycleOnly()
    {
        // Arrange
        var (poller, reader, metrics) = CreateLongString("Text");
        reader.Reject(130, exceptionCode: 6);
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        reader.Accept(130);

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var recoveredCycle = Apply(poller);

        // Assert
        Assert.Equal(7, Assert.Single(failedCycle).Value);
        Assert.Equal("Text", Assert.Single(recoveredCycle).Value);
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.Equal(0, metrics.UnavailablePropertyCount);
        Assert.Equal(3, metrics.BatchCount);
    }

    [Fact]
    public async Task WhenSecondReadOfLongStringFailsTransiently_ThenItIsSkippedForThatCycleOnly()
    {
        // Arrange (request 2 is the first request of the second read)
        var (poller, reader, metrics) = CreateLongString(new string('A', 300));
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        var changed = new string('B', 300);
        SetLongString(reader, changed);
        reader.Requests.Clear();
        reader.RequestReceived = index =>
        {
            if (index == 2)
            {
                reader.Reject(0, exceptionCode: 6);
            }
        };

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        reader.RequestReceived = null;
        reader.Accept(0);
        await poller.ReadAsync(reader, CancellationToken.None);
        var recoveredCycle = Apply(poller);

        // Assert
        Assert.Empty(failedCycle);
        Assert.Equal(changed, Assert.Single(recoveredCycle).Value);
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.Equal(0, metrics.UnavailablePropertyCount);
        Assert.Equal(3, metrics.BatchCount);
    }

    [Fact]
    public async Task WhenLaterRequestOfTheConfirmingReadFailsTransiently_ThenNothingIsAppliedAndTheNextCycleRecovers()
    {
        // Arrange (request 3 is the second request of the confirming read)
        var logger = new RecordingLogger();
        var (poller, reader, metrics) = CreateLongString(new string('A', 300), logger);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        var changed = new string('B', 300);
        SetLongString(reader, changed);
        reader.Requests.Clear();
        reader.RequestReceived = index =>
        {
            if (index == 3)
            {
                reader.Reject(130, exceptionCode: 6);
            }
        };

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var failedCycle = Apply(poller);
        var failedCycleRequests = reader.Requests.ToArray();
        reader.RequestReceived = null;
        reader.Accept(130);
        reader.Requests.Clear();
        await poller.ReadAsync(reader, CancellationToken.None);
        var recoveredCycle = Apply(poller);

        // Assert
        Assert.Empty(failedCycle);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, SecondChunk, AfterRequest }, failedCycleRequests);
        Assert.Equal(changed, Assert.Single(recoveredCycle).Value);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, SecondChunk, AfterRequest }, reader.Requests);
        Assert.Equal(1, metrics.TotalFailedRequests);
        Assert.Contains("read of 25 HoldingRegister from 125", Assert.Single(logger.Warnings));
    }

    [Fact]
    public async Task WhenFirstReadOfLongStringIsTorn_ThenNothingIsAppliedUntilTwoReadsAgree()
    {
        // Arrange (the device switches to the new value after answering the first request)
        var next = new string('B', 300);
        var (poller, reader, _) = CreateLongString(new string('A', 300));
        reader.RequestReceived = index =>
        {
            if (index == 1)
            {
                SetLongString(reader, next);
            }
        };

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var tornCycle = Apply(poller);
        var tornCycleRequests = reader.Requests.ToArray();
        await poller.ReadAsync(reader, CancellationToken.None);
        var nextCycle = Apply(poller);

        // Assert
        Assert.Equal(7, Assert.Single(tornCycle).Value);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, AfterRequest }, tornCycleRequests);
        Assert.Equal(next, nextCycle[nameof(LongStringSubject.Text)]);
    }

    [Fact]
    public async Task WhenOnlyALaterRequestOfTheSecondReadDiffers_ThenThePreviousValueIsKept()
    {
        // Arrange (the device changes the end of the string after answering the first read)
        var previous = new string('A', 300);
        var first = new string('A', 260) + "First";
        var second = new string('A', 260) + "Second";
        var (poller, reader, _) = CreateLongString(previous);
        await poller.ReadAsync(reader, CancellationToken.None);
        Apply(poller);
        SetLongString(reader, first);
        reader.Requests.Clear();
        reader.RequestReceived = index =>
        {
            if (index == 2)
            {
                SetLongString(reader, second);
            }
        };

        // Act
        await poller.ReadAsync(reader, CancellationToken.None);
        var mismatchCycle = Apply(poller);
        var mismatchCycleRequests = reader.Requests.ToArray();
        await poller.ReadAsync(reader, CancellationToken.None);
        var nextCycle = Apply(poller);

        // Assert
        Assert.Empty(mismatchCycle);
        Assert.Equal(new[] { FirstChunk, SecondChunk, FirstChunk, SecondChunk, AfterRequest }, mismatchCycleRequests);
        Assert.Equal(second, Assert.Single(nextCycle).Value);
    }

    [Fact]
    public async Task WhenLongStringReadsKeepDisagreeing_ThenAWarningIsLoggedOncePerStreak()
    {
        // Arrange (the device changes the string before answering every request)
        var logger = new RecordingLogger();
        var (poller, reader, _) = CreateLongString("Initial", logger);
        void ChangeOnEveryRequest(int index) => SetLongString(reader, $"Value {index}");

        async Task ReadCyclesAsync(int count)
        {
            for (var cycle = 0; cycle < count; cycle++)
            {
                await poller.ReadAsync(reader, CancellationToken.None);
                Apply(poller);
            }
        }

        // Act
        reader.RequestReceived = ChangeOnEveryRequest;
        await ReadCyclesAsync(2);
        var warningsBeforeThreshold = logger.Warnings.Count;
        await ReadCyclesAsync(3);
        var warningsOfFirstStreak = logger.Warnings.Count;

        reader.RequestReceived = null;
        await poller.ReadAsync(reader, CancellationToken.None);
        var settledCycle = Apply(poller);

        reader.RequestReceived = ChangeOnEveryRequest;
        await ReadCyclesAsync(3);

        // Assert
        Assert.Equal(0, warningsBeforeThreshold);
        Assert.Equal(1, warningsOfFirstStreak);
        Assert.True(settledCycle.ContainsKey(nameof(LongStringSubject.Text)));
        Assert.Equal(2, logger.Warnings.Count);
        Assert.All(logger.Warnings, warning => Assert.Contains("Text (HoldingRegister 0 to 149, unit 1)", warning));
    }

    [Fact]
    public async Task WhenEqualGuardFails_ThenGuardedValuesAreNullAndTheGuardIsApplied()
    {
        // Arrange
        var (poller, reader, _) = CreateGuarded();
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);

        // Act
        var applied = await ReadAndApplyAsync(poller, reader);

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
        // Arrange
        var (poller, reader, _) = CreateGuarded();
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        await ReadAndApplyAsync(poller, reader);

        // Act
        var applied = await ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Empty(applied);
    }

    [Fact]
    public async Task WhenGuardPassesAgain_ThenUnchangedValuesAreAppliedAgain()
    {
        // Arrange
        var (poller, reader, _) = CreateGuarded();
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        await ReadAndApplyAsync(poller, reader);
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 103);

        // Act
        var applied = await ReadAndApplyAsync(poller, reader);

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
        var subject = new NotZeroGuardedSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 15000);
        reader.SetRegister(1, 5);
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);

        // Act
        var applied = await ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Null(applied[nameof(NotZeroGuardedSubject.Rated)]);
        Assert.Null(applied[nameof(NotZeroGuardedSubject.Value)]);
        Assert.Equal(2, applied.Count);
    }

    [Fact]
    public async Task WhenGuardReadFailsTransiently_ThenGuardedValuesKeepTheirLastValue()
    {
        // Arrange (the guard is read in a request of its own)
        var subject = new SeparateGuardSubject(CreateContext());
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        var poller = CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(10, 5);
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(10, 6);
        reader.Reject(0, exceptionCode: 6);

        // Act
        var failedCycle = await ReadAndApplyAsync(poller, reader);
        reader.Accept(0);
        var recoveredCycle = await ReadAndApplyAsync(poller, reader);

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
        await ReadAndApplyAsync(poller, reader);
        var requestCountBefore = poller.RequestCount;
        reader.Reject(0);

        // Act
        var rejectedCycle = await ReadAndApplyAsync(poller, reader);
        reader.Requests.Clear();
        var nextCycle = await ReadAndApplyAsync(poller, reader);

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
    public async Task WhenScaleFactorIsRejected_ThenItsDependentBecomesUnavailableAndNull()
    {
        // Arrange
        var (poller, reader) = CreateSeparateScaleFactor();
        await ReadAndApplyAsync(poller, reader);
        reader.Reject(0);

        // Act
        var rejectedCycle = await ReadAndApplyAsync(poller, reader);
        reader.Requests.Clear();
        var nextCycle = await ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Null(rejectedCycle[nameof(SeparateScaleFactorSubject.Factor)]);
        Assert.Null(rejectedCycle[nameof(SeparateScaleFactorSubject.Scaled)]);
        Assert.Equal(2, rejectedCycle.Count);
        Assert.Empty(nextCycle);
        Assert.Empty(reader.Requests);
    }

    [Fact]
    public async Task WhenScaleFactorReadFailsTransiently_ThenTheChangedValueIsNotScaledWithTheOldFactor()
    {
        // Arrange (the device changes the scale factor while its read fails)
        var (poller, reader) = CreateSeparateScaleFactor();
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, unchecked((ushort)-2));
        reader.SetRegister(10, 124);
        reader.Reject(0, exceptionCode: 6);

        // Act
        var failedCycle = await ReadAndApplyAsync(poller, reader);
        reader.Accept(0);
        var recoveredCycle = await ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.False(failedCycle.ContainsKey(nameof(SeparateScaleFactorSubject.Scaled)));
        Assert.Equal(1.24m, recoveredCycle[nameof(SeparateScaleFactorSubject.Scaled)]);
        Assert.Equal((short)-2, recoveredCycle[nameof(SeparateScaleFactorSubject.Factor)]);
    }

    [Fact]
    public async Task WhenScaleFactorIsInAnotherBatchOfTheSameCycle_ThenTheValueIsApplied()
    {
        // Arrange
        var (poller, reader) = CreateSeparateScaleFactor();
        await ReadAndApplyAsync(poller, reader);
        reader.SetRegister(10, 124);

        // Act
        var applied = await ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Equal(2, poller.Batches.Count);
        Assert.Equal(12.4m, Assert.Single(applied).Value);
    }
}
