using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Modbus.Client.Polling;
using Namotion.Interceptor.Modbus.Mapping;
using Namotion.Interceptor.Modbus.Tests.Testing;

namespace Namotion.Interceptor.Modbus.Tests.Client.Polling;

public partial class ModbusPollerUnreadTests
{
    private const int MaximumUnreadCycles = 3;
    private const int GatewayTargetFailedToRespond = 11;

    // Every mapping is read in a request of its own.
    [InterceptorSubject]
    public partial class UnreadSubject
    {
        [ModbusRegister(0, ModbusDataType.U16)]
        public partial int? First { get; set; }

        [ModbusRegister(10, ModbusDataType.U16)]
        public partial int? Second { get; set; }

        [ModbusRegister(20, ModbusDataType.String, Length = 2)]
        public partial string? Text { get; set; }

        [ModbusRegister(30, ModbusDataType.U16)]
        public partial int Count { get; set; }
    }

    private static (ModbusPoller Poller, FakeRegisterReader Reader) Create(int? maximumUnreadCycles = MaximumUnreadCycles)
    {
        var subject = new UnreadSubject(ModbusPollerTests.CreateContext());
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 4);
        reader.SetRegister(10, 5);
        reader.SetRegister(20, 0x4142);
        reader.SetRegister(21, 0x4344);
        reader.SetRegister(30, 7);
        return (CreatePoller(subject, maximumUnreadCycles), reader);
    }

    private static ModbusPoller CreatePoller(IInterceptorSubject subject, int? maximumUnreadCycles)
    {
        var bindings = ModbusRegisterResolver.Resolve(subject, 1, new HashSet<PropertyReference>());
        return ModbusPollerTests.CreatePoller(bindings, 0, new ModbusPollingMetrics(), NullLogger.Instance, maximumUnreadCycles);
    }

    private static async Task<List<Dictionary<string, object?>>> ReadAndApplyAsync(ModbusPoller poller, FakeRegisterReader reader, int cycleCount)
    {
        var cycles = new List<Dictionary<string, object?>>();
        for (var cycle = 0; cycle < cycleCount; cycle++)
        {
            cycles.Add(await ModbusPollerTests.ReadAndApplyAsync(poller, reader));
        }

        return cycles;
    }

    private static PropertyReference GetProperty(ModbusPoller poller, string name)
        => poller.Bindings.Single(binding => binding.Property.Name == name).Property;

    [Fact]
    public async Task WhenAMappingStaysUnreadForTheMaximumCycles_ThenItIsSetToNullOnce()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(10, exceptionCode: GatewayTargetFailedToRespond);

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles + 2);

        // Assert
        Assert.Empty(cycles[0]);
        Assert.Empty(cycles[1]);
        Assert.Null(Assert.Single(cycles[2], pair => pair.Key == nameof(UnreadSubject.Second)).Value);
        Assert.Single(cycles[2]);
        Assert.Empty(cycles[3]);
        Assert.Empty(cycles[4]);
    }

    [Fact]
    public async Task WhenAMappingIsWrittenLocallyWhileItStaysUnread_ThenNullIsAppliedAgain()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(10, exceptionCode: GatewayTargetFailedToRespond);
        await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles);
        poller.RequestReapply(GetProperty(poller, nameof(UnreadSubject.Second)));

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, 2);

        // Assert
        Assert.Null(Assert.Single(cycles[0]).Value);
        Assert.Empty(cycles[1]);
    }

    [Fact]
    public async Task WhenAMappingIsWrittenLocallyBeforeTheMaximumIsReached_ThenItIsNullOnceTheMaximumIsReached()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(10, exceptionCode: GatewayTargetFailedToRespond);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        poller.RequestReapply(GetProperty(poller, nameof(UnreadSubject.Second)));

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles);

        // Assert
        Assert.Empty(cycles[0]);
        Assert.Null(Assert.Single(cycles[1]).Value);
        Assert.Empty(cycles[2]);
    }

    [Fact]
    public async Task WhenANulledMappingIsReadAgain_ThenItsUnchangedValueIsApplied()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(10, exceptionCode: GatewayTargetFailedToRespond);
        await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles + 1);
        reader.Accept(10);

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, 2);

        // Assert
        Assert.Equal(5, Assert.Single(cycles[0]).Value);
        Assert.Empty(cycles[1]);
    }

    [Fact]
    public async Task WhenAMappingIsReadBeforeTheMaximumIsReached_ThenItsCountStartsOver()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Act
        reader.Reject(10, exceptionCode: GatewayTargetFailedToRespond);
        var firstUnreadCycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles - 1);
        reader.Accept(10);
        var readCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(10, exceptionCode: GatewayTargetFailedToRespond);
        var secondUnreadCycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles - 1);

        // Assert
        Assert.All(firstUnreadCycles, Assert.Empty);
        Assert.Empty(readCycle);
        Assert.All(secondUnreadCycles, Assert.Empty);
    }

    [Fact]
    public async Task WhenAStringStaysUnread_ThenItKeepsItsLastValueAndIsAppliedNormallyWhenReadAgain()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(20, exceptionCode: GatewayTargetFailedToRespond);

        // Act
        var unreadCycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles + 1);
        reader.Accept(20);
        var unchangedCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(21, 0x4345);
        var changedCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.All(unreadCycles, Assert.Empty);
        Assert.Empty(unchangedCycle);
        Assert.Equal("ABCE", Assert.Single(changedCycle).Value);
    }

    [Fact]
    public async Task WhenANonNullablePropertyStaysUnread_ThenItKeepsItsLastValueAndIsAppliedInFullWhenReadAgain()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(30, exceptionCode: GatewayTargetFailedToRespond);

        // Act
        var unreadCycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles + 1);
        reader.Accept(30);
        var readCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.All(unreadCycles, Assert.Empty);
        Assert.Equal(7, Assert.Single(readCycle).Value);
    }

    [Fact]
    public async Task WhenTheOptionIsOff_ThenAnUnreadMappingKeepsItsLastValue()
    {
        // Arrange
        var (poller, reader) = Create(maximumUnreadCycles: null);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(10, exceptionCode: GatewayTargetFailedToRespond);

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, 10);

        // Assert
        Assert.All(cycles, Assert.Empty);
    }

    [Fact]
    public async Task WhenAScaleFactorStaysUnread_ThenTheScaleFactorAndItsValueAreNull()
    {
        // Arrange (the scale factor and the value are read in requests of their own)
        var poller = CreatePoller(new ModbusPollerTests.SeparateScaleFactorSubject(ModbusPollerTests.CreateContext()), MaximumUnreadCycles);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, unchecked((ushort)-1));
        reader.SetRegister(10, 123);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(0, exceptionCode: GatewayTargetFailedToRespond);

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles);
        reader.Accept(0);
        var readCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);

        // Assert
        Assert.Empty(cycles[1]);
        Assert.Null(cycles[2][nameof(ModbusPollerTests.SeparateScaleFactorSubject.Factor)]);
        Assert.Null(cycles[2][nameof(ModbusPollerTests.SeparateScaleFactorSubject.Scaled)]);
        Assert.Equal((short)-1, readCycle[nameof(ModbusPollerTests.SeparateScaleFactorSubject.Factor)]);
        Assert.Equal(12.3m, readCycle[nameof(ModbusPollerTests.SeparateScaleFactorSubject.Scaled)]);
    }

    [Fact]
    public async Task WhenAGuardStaysUnread_ThenTheGuardAndItsValuesAreNull()
    {
        // Arrange (the guard and the value are read in requests of their own)
        var poller = CreatePoller(new ModbusPollerGuardTests.SeparateGuardSubject(ModbusPollerTests.CreateContext()), MaximumUnreadCycles);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(10, 5);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(0, exceptionCode: GatewayTargetFailedToRespond);

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles);

        // Assert
        Assert.Empty(cycles[1]);
        Assert.Null(cycles[2][nameof(ModbusPollerGuardTests.SeparateGuardSubject.Id)]);
        Assert.Null(cycles[2][nameof(ModbusPollerGuardTests.SeparateGuardSubject.Value)]);
    }

    [Fact]
    public async Task WhenTheGuardOfANulledValueStaysUnread_ThenTheValueIsNotSetToNullAgain()
    {
        // Arrange
        var poller = CreatePoller(new ModbusPollerGuardTests.SeparateGuardSubject(ModbusPollerTests.CreateContext()), MaximumUnreadCycles);
        var reader = new FakeRegisterReader();
        reader.SetRegister(0, 103);
        reader.SetRegister(10, 5);
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.SetRegister(0, 0);
        var failingCycle = await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(0, exceptionCode: GatewayTargetFailedToRespond);

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles + 1);

        // Assert
        Assert.Null(failingCycle[nameof(ModbusPollerGuardTests.SeparateGuardSubject.Value)]);
        Assert.Null(Assert.Single(cycles[2], pair => pair.Key == nameof(ModbusPollerGuardTests.SeparateGuardSubject.Id)).Value);
        Assert.All(cycles, cycle => Assert.DoesNotContain(nameof(ModbusPollerGuardTests.SeparateGuardSubject.Value), cycle.Keys));
    }

    [Fact]
    public async Task WhenAMappingIsUnavailable_ThenItIsSetToNullOnlyOnce()
    {
        // Arrange
        var (poller, reader) = Create();
        await ModbusPollerTests.ReadAndApplyAsync(poller, reader);
        reader.Reject(10);

        // Act
        var cycles = await ReadAndApplyAsync(poller, reader, MaximumUnreadCycles + 2);

        // Assert
        Assert.Null(Assert.Single(cycles[0]).Value);
        Assert.All(cycles.Skip(1), Assert.Empty);
    }
}
