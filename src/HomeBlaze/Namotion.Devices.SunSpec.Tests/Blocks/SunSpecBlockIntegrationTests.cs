using HomeBlaze.Abstractions;
using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Models;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor.Modbus.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;

namespace Namotion.Devices.SunSpec.Tests.Blocks;

[Trait("Category", "Integration")]
[Collection(SunSpecIntegrationCollection.Name)]
public class SunSpecBlockIntegrationTests
{
    private const int BlockAddress = 57600;
    private const int BlockLength = 0x8A;
    private const int RatedEnergyOffset = 0x42;
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    private static SunSpecTestChain CreateChain(int power = 1500) => new SunSpecTestChain()
        .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge", ["Md"] = "NX20K", ["DA"] = 1 }, length: 65)
        .AddModel(103, new Dictionary<string, object?> { ["W"] = power, ["W_SF"] = 0 });

    private static ushort[] LowWordFirst(float value)
    {
        var bits = BitConverter.SingleToUInt32Bits(value);
        return [(ushort)bits, (ushort)(bits >> 16)];
    }

    private static void ServeBattery(SunSpecTestServer server, float stateOfEnergy, float power)
    {
        server.AllowRange(BlockAddress, BlockAddress + BlockLength);
        server.WriteRegisters(BlockAddress, new ushort[BlockLength]);
        server.WriteRegisters(BlockAddress + RatedEnergyOffset, LowWordFirst(15000f));
        server.WriteRegisters(BlockAddress + 0x84, LowWordFirst(stateOfEnergy));
        server.WriteRegisters(BlockAddress + 0x74, LowWordFirst(power));
    }

    private static readonly SunSpecBlockConfiguration Battery1 = new() { Name = "Battery1", Definition = "solaredge_battery", Address = BlockAddress };

    private static SunSpecBlock? GetBlock(SunSpecDevice device) => device.Units.GetValueOrDefault(1)?.Blocks.GetValueOrDefault("Battery1");

    private static object? GetValue(SunSpecBlock block, string name) => block.TryGetRegisteredSubject()?.TryGetProperty(name)?.GetValue();

    private static bool HasRegisterProperties(SunSpecBlock block)
        => block.TryGetRegisteredSubject()!.Properties.Any(property => property.ReflectionAttributes.OfType<ModbusRegisterAttribute>().Any());

    private static (byte UnitId, int Address, int Quantity)[] GetBlockRequests(SunSpecTestServer server)
        => server.Requests.Where(request => request.Address < BlockAddress + BlockLength && request.Address + request.Quantity > BlockAddress).ToArray();

    [Fact]
    public async Task WhenBlockAnswers_ThenItsValuesArePolled()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device) is { } block && GetValue(block, "StateOfEnergy") is 0.555m, WaitTimeout, message: "The block should be read.");
        var block = GetBlock(host.Device)!;
        Assert.Equal(SunSpecBlockState.Active, block.State);
        Assert.Equal(1200m, GetValue(block, "Power"));
        Assert.DoesNotContain(server.Requests, request => request.Address < BlockAddress + 0x6C && request.Address + request.Quantity > BlockAddress + 0x4C);
    }

    [Fact]
    public async Task WhenBlockAnswers_ThenTheProbeReadsExactlyWhatIsPolled()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);
        var expected = SunSpecBlockRanges.GetReadRanges(SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"], maximumGap: 2)
            .Select(range => ((byte)1, BlockAddress + range.Offset, range.Count))
            .ToArray();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlockRequests(server).Length >= expected.Length * 3, WaitTimeout, message: "The block should be probed and polled.");

        // Assert
        var requests = GetBlockRequests(server);
        Assert.Equal(expected, requests.Take(expected.Length));
        var polls = requests.Skip(expected.Length).ToArray();
        Assert.All(polls, request => Assert.Contains(request, expected));
        Assert.Equal(expected.Order(), polls.Distinct().Order());
    }

    [Fact]
    public async Task WhenRatedEnergyOfABatteryBlockIsZero_ThenItsValuesAreNull()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device) is { State: SunSpecBlockState.Active } block && GetValue(block, "StateOfEnergy") is 0.555m &&
                  GetValue(block, "RatedEnergy") is 15000m && GetValue(block, "Power") is 1200m,
            WaitTimeout, message: "The block should be read.");
        var block = GetBlock(host.Device)!;

        // Act
        server.WriteRegisters(BlockAddress + RatedEnergyOffset, [0, 0]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetValue(block, "StateOfEnergy") is null && GetValue(block, "RatedEnergy") is null && GetValue(block, "Power") is null,
            WaitTimeout, message: "The values should be null while the rated energy is zero.");
        server.WriteRegisters(BlockAddress + RatedEnergyOffset, LowWordFirst(15000f));
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetValue(block, "StateOfEnergy") is 0.555m && GetValue(block, "RatedEnergy") is 15000m && GetValue(block, "Power") is 1200m,
            WaitTimeout, message: "The values should be back with the rated energy.");
    }

    [Fact]
    public async Task WhenBlockIsRejected_ThenItIsSwitchedOffAndTheChainIsStillRead()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == SunSpecBlockState.Rejected, WaitTimeout, message: "The block should be rejected.");
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.Status == ServiceStatus.Running, WaitTimeout, message: "The device should run.");
        Assert.Contains("Battery1", host.Device.StatusMessage);
        Assert.Null(GetValue(GetBlock(host.Device)!, "StateOfEnergy"));
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
    }

    [Fact]
    public async Task WhenBlockGetsAReplyThatDoesNotFit_ThenItIsSwitchedOffAndTheChainIsStillRead()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 40f, power: 900f);
        await using var proxy = new MalformingModbusProxy(server.Port, BlockAddress, BlockAddress + BlockLength);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(proxy.Port, device => device.Blocks = [Battery1]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == SunSpecBlockState.Malformed, WaitTimeout, message: "The block should be switched off as malformed.");
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Status == ServiceStatus.Running && host.Device.Units.GetValueOrDefault(1)?.Devices.Length > 0,
            WaitTimeout,
            message: "The chain should be read.");
        Assert.Contains("Battery1", host.Device.StatusMessage);
        Assert.Single(GetBlockRequests(server));
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
    }

    [Fact]
    public async Task WhenEveryProbeReadOfABlockIsAnsweredBusy_ThenTheBlockIsNamedPendingAndProbedAgainByTheRediscovery()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 40f, power: 900f);
        server.SetBusyRange(BlockAddress, BlockAddress + BlockLength);
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.Blocks = [Battery1];
            device.MinimumRediscoveryInterval = TimeSpan.FromMilliseconds(500);
        });
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Status == ServiceStatus.Running && GetBlock(host.Device)?.State == SunSpecBlockState.Pending,
            WaitTimeout,
            message: "The block should stay pending.");
        Assert.Contains("Battery1", host.Device.StatusMessage);
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));

        // Act
        server.ClearBusyRanges();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device) is { State: SunSpecBlockState.Active } block && GetValue(block, "StateOfEnergy") is 0.4m,
            WaitTimeout,
            message: "The rediscovery should probe the block again and read it.");
    }

    [Fact]
    public async Task WhenRejectedBlockIsRediscoveredAfterAChainChange_ThenItIsNotReadAgain()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device)?.State == SunSpecBlockState.Rejected && host.Device.IsConnected, WaitTimeout, message: "The block should be rejected.");
        var discoveryCount = host.Device.DiscoveryCount;
        var probeRequests = GetBlockRequests(server);

        // Act
        server.WriteChain(new SunSpecTestChain()
            .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge" }, length: 65)
            .AddModel(203, new Dictionary<string, object?> { ["W"] = 300, ["W_SF"] = 0 }));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.DiscoveryCount > discoveryCount &&
                  host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecAcMeter>().FirstOrDefault()?.MeasuredPower == 300m,
            WaitTimeout,
            message: "The changed chain should be discovered and read.");
        Assert.Single(probeRequests);
        Assert.Equal(probeRequests, GetBlockRequests(server));
        Assert.Equal(SunSpecBlockState.Rejected, GetBlock(host.Device)!.State);
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
    }

    [Fact]
    public async Task WhenBlockConfigurationChangesAfterARejection_ThenTheBlockIsProbedAgain()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1 with { Address = BlockAddress + 0x100 }]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == SunSpecBlockState.Rejected, WaitTimeout, message: "The block should be rejected.");
        ServeBattery(server, stateOfEnergy: 40f, power: 900f);

        // Act
        host.Device.Blocks = [Battery1];
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device) is { State: SunSpecBlockState.Active } block && GetValue(block, "StateOfEnergy") is 0.4m,
            WaitTimeout,
            message: "The block should be probed again and read.");
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.IsConnected && host.Device.StatusMessage == "1 known block available", WaitTimeout, message: "The status should only suggest the other block.");
    }

    [Theory]
    [InlineData(SunSpecBlockState.Rejected)]
    [InlineData(SunSpecBlockState.NotAnswered)]
    public async Task WhenOnlyOtherSettingsChangeAfterTheBlockIsSwitchedOff_ThenItIsNotProbedAgain(SunSpecBlockState state)
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        if (state == SunSpecBlockState.NotAnswered)
        {
            server.SetDroppedRange(BlockAddress, BlockAddress + BlockLength);
        }

        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == state, WaitTimeout, message: "The block should be switched off.");
        var discoveryCount = host.Device.DiscoveryCount;

        // Act
        host.Device.PollingInterval = HostedSunSpecDevice.TestPollingInterval * 2;
        host.Device.Blocks = [Battery1 with { }];
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.DiscoveryCount > discoveryCount && host.Device.IsConnected,
            WaitTimeout,
            message: "The device should connect again.");
        Assert.Single(GetBlockRequests(server));
        Assert.Equal(state, GetBlock(host.Device)!.State);
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
    }

    [Fact]
    public async Task WhenPortChangesAfterTheBlockIsSwitchedOff_ThenTheBlockIsProbedAgain()
    {
        // Arrange
        using var stallingServer = new SunSpecTestServer();
        stallingServer.Start((1, CreateChain()));
        stallingServer.SetDroppedRange(BlockAddress, BlockAddress + BlockLength);
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 40f, power: 900f);
        await using var host = await HostedSunSpecDevice.StartAsync(stallingServer.Port, device => device.Blocks = [Battery1]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == SunSpecBlockState.NotAnswered, WaitTimeout, message: "The block should be switched off.");

        // Act
        host.Device.Port = server.Port;
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device) is { State: SunSpecBlockState.Active } block && GetValue(block, "StateOfEnergy") is 0.4m,
            WaitTimeout,
            message: "The block should be probed on the other endpoint and read.");
    }

    [Fact]
    public async Task WhenBlockOverlapsTheChain_ThenItIsNotRead()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        var overlapping = Battery1 with { Address = 40010 };

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [overlapping]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device)?.State == SunSpecBlockState.Overlapping && host.Device.Status == ServiceStatus.Running,
            WaitTimeout,
            message: "The block should be switched off.");
        Assert.Contains("Battery1", host.Device.StatusMessage);
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task WhenBlockIsWithinTheRegisterGapOfTheChain_ThenItIsNotRead(int gap)
    {
        // Arrange
        var chain = CreateChain();
        var address = chain.MarkerAddress + chain.Build().Length + gap;
        using var server = new SunSpecTestServer();
        server.Start((1, chain));
        server.AllowRange(address, address + BlockLength);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1 with { Address = address }]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device)?.State == SunSpecBlockState.Overlapping && host.Device.Status == ServiceStatus.Running,
            WaitTimeout,
            message: "The block should be switched off.");
        Assert.DoesNotContain(server.Requests, request => request.Address + request.Quantity > address);
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
    }

    [Fact]
    public async Task WhenBlockIsBeyondTheRegisterGapOfTheChain_ThenItIsRead()
    {
        // Arrange
        var chain = CreateChain();
        var address = chain.MarkerAddress + chain.Build().Length + 3;
        using var server = new SunSpecTestServer();
        server.Start((1, chain));
        server.AllowRange(address, address + BlockLength);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1 with { Address = address }]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device)?.State == SunSpecBlockState.Active && host.Device.Status == ServiceStatus.Running,
            WaitTimeout,
            message: "The block should be read.");
        Assert.True(HasRegisterProperties(GetBlock(host.Device)!));
    }

    [Fact]
    public async Task WhenBlockIsNotAnswered_ThenItIsReadOnceAndTheDeviceRecovers()
    {
        // Arrange
        using var server = new SunSpecTestServer { SilenceDuration = TimeSpan.FromSeconds(1) };
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);
        server.SetSilentRange(BlockAddress, BlockAddress + BlockLength);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.Blocks = [Battery1];
            device.RequestTimeout = TimeSpan.FromMilliseconds(300);
            device.MinimumReconnectBackOffDelay = HostedSunSpecDevice.TestPollingInterval;
        });
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == SunSpecBlockState.NotAnswered, WaitTimeout, message: "The block should be switched off.");
        server.WriteChain(CreateChain(power: 2500));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecInverter>().FirstOrDefault()?.MeasuredPower == -2500m,
            WaitTimeout, message: "The chain should be read again after the timeout.");
        Assert.Equal(1, server.Requests.Count(request => request.Address < BlockAddress + BlockLength && request.Address + request.Quantity > BlockAddress));
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.IsConnected && host.Device.StatusMessage is { } message && message.Contains("Battery1", StringComparison.Ordinal),
            WaitTimeout, message: "The status should name the block that is not read.");
    }

    [Fact]
    public async Task WhenBlockStopsAnsweringWhilePolled_ThenItIsProbedOnceMoreAndThenNotReadAgain()
    {
        // Arrange
        using var server = new SunSpecTestServer { SilenceDuration = TimeSpan.FromSeconds(1) };
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);
        var expectedProbe = SunSpecBlockRanges.GetReadRanges(SunSpecBlockDefinitions.GetBuiltIn()["solaredge_battery"], maximumGap: 2)
            .Select(range => ((byte)1, BlockAddress + range.Offset, range.Count))
            .ToArray();
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.Blocks = [Battery1];
            device.RequestTimeout = TimeSpan.FromMilliseconds(300);
            device.MinimumReconnectBackOffDelay = HostedSunSpecDevice.TestPollingInterval;
        });
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetBlock(host.Device) is { State: SunSpecBlockState.Active } block && GetValue(block, "StateOfEnergy") is 0.555m,
            WaitTimeout, message: "The block should be probed and polled.");
        var requestCountBeforeSilence = GetBlockRequests(server).Length;

        // Act
        server.SetSilentRange(BlockAddress, BlockAddress + BlockLength);
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == SunSpecBlockState.NotAnswered, WaitTimeout, message: "The block should be switched off.");
        server.WriteChain(CreateChain(power: 2500));
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecInverter>().FirstOrDefault()?.MeasuredPower == -2500m,
            WaitTimeout, message: "The chain should be polled after the reconnect.");
        var requestCountAfterSwitchOff = GetBlockRequests(server).Length;
        server.WriteChain(CreateChain(power: 3000));
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecInverter>().FirstOrDefault()?.MeasuredPower == -3000m,
            WaitTimeout, message: "The chain should still be polled.");

        // Assert
        var requests = GetBlockRequests(server);
        Assert.Equal(expectedProbe, requests.Take(expectedProbe.Length));

        // Every read of the block starts with its first range: the poll that timed out and the probe at the next connect,
        // plus at most one poll that started just before the range went silent.
        var readsAfterSilence = requests.Skip(requestCountBeforeSilence).Count(request => request.Address == BlockAddress);
        Assert.InRange(readsAfterSilence, 2, 3);
        Assert.Equal(requestCountAfterSwitchOff, requests.Length);

        // The properties from the earlier discovery stay, excluded from polling and cleared.
        var block = GetBlock(host.Device)!;
        Assert.Equal(SunSpecBlockState.NotAnswered, block.State);
        Assert.Null(GetValue(block, "StateOfEnergy"));
        Assert.Null(GetValue(block, "Power"));
    }

    [Theory]
    [InlineData(0x43160000u)] // 150.0f
    [InlineData(0x7FC00000u)] // NaN, the SunSpec float32 "not implemented" value
    public async Task WhenStateOfEnergyIsAboveItsMaximumOrNotImplemented_ThenItReadsAsNull(uint rawValue)
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device) is { } block && GetValue(block, "StateOfEnergy") is 0.555m, WaitTimeout, message: "The block should be read.");
        var block = GetBlock(host.Device)!;

        // Act: both points are read in one request, so the poll that reads the new power also reads the new level.
        server.WriteRegisters(BlockAddress + 0x84, [(ushort)rawValue, (ushort)(rawValue >> 16)]);
        server.WriteRegisters(BlockAddress + 0x74, LowWordFirst(1300f));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetValue(block, "Power") is 1300m, WaitTimeout, message: "The new power should be read.");
        Assert.Null(GetValue(block, "StateOfEnergy"));
    }

    [Fact]
    public async Task WhenBlockIsNotAnswered_ThenTheStatusNamesItDuringTheReconnectDelay()
    {
        // Arrange
        using var server = new SunSpecTestServer { SilenceDuration = TimeSpan.FromSeconds(1) };
        server.Start((1, CreateChain()));
        server.SetSilentRange(BlockAddress, BlockAddress + BlockLength);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.Blocks = [Battery1];
            device.RequestTimeout = TimeSpan.FromMilliseconds(300);
            device.MinimumReconnectBackOffDelay = TimeSpan.FromMinutes(1);
        });

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.StatusMessage?.StartsWith("The device stopped answering; next attempt in 60 seconds", StringComparison.Ordinal) == true,
            WaitTimeout, message: "The device should wait before reconnecting.");
        Assert.Equal(ServiceStatus.Error, host.Device.Status);
        Assert.Contains("Battery1 (0xE100): the device stopped answering while reading it", host.Device.StatusMessage);
    }

    [Fact]
    public async Task WhenBlockReadLosesTheConnection_ThenItIsReadOnceAndTheChainIsStillPolled()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);
        server.SetDroppedRange(BlockAddress, BlockAddress + BlockLength);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.Blocks = [Battery1]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device)?.State == SunSpecBlockState.NotAnswered, WaitTimeout, message: "The block should be switched off.");
        server.WriteChain(CreateChain(power: 2500));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecInverter>().FirstOrDefault()?.MeasuredPower == -2500m,
            WaitTimeout, message: "The chain should be polled after the reconnect.");
        Assert.Single(GetBlockRequests(server));
        Assert.False(HasRegisterProperties(GetBlock(host.Device)!));
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.IsConnected && host.Device.StatusMessage is { } message && message.Contains("Battery1", StringComparison.Ordinal),
            WaitTimeout, message: "The status should name the block that is not read.");
    }

    [Fact]
    public async Task WhenAKnownBlockSitsAtTheChain_ThenItIsNotSuggested()
    {
        // Arrange: a block of 10 registers at 40002 overlaps model 1; its second address is far from everything.
        using var definitions = new TemporaryDefinitionsFolder();
        definitions.WriteBlockFile("at_chain.json", """
            { "name": "at_chain", "label": "AtChain", "match": { "manufacturer": "SolarEdge" }, "addresses": [ 40002, 60000 ],
              "group": { "name": "at_chain", "points": [ { "name": "A", "type": "string", "size": 10 } ] } }
            """);
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.ModelDefinitionsPath = definitions.ModelsDirectory);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.SuggestedBlocks.Length == 3, WaitTimeout, message: "The battery blocks and the far address should be suggested.");
        var suggestion = Assert.Single(host.Device.SuggestedBlocks, suggestion => suggestion.Definition == "at_chain");
        Assert.Equal(60000, suggestion.Address);
    }

    [Fact]
    public async Task WhenABlockIsConfiguredAndADefinitionFileIsInvalid_ThenTheDeviceReportsTheFileWithoutConnecting()
    {
        // Arrange
        using var definitions = new TemporaryDefinitionsFolder();
        definitions.WriteBlockFile("solaredge_battery.json", "{ \"name\": \"solaredge_battery\", ");
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.ModelDefinitionsPath = definitions.ModelsDirectory;
            device.Blocks = [Battery1];
        });

        // Assert
        // The status is written before its message.
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device is { Status: ServiceStatus.Error, StatusMessage: not null }, WaitTimeout, message: "The device should report the invalid file.");
        Assert.StartsWith("Block definition file solaredge_battery.json is invalid: ", host.Device.StatusMessage);
        Assert.False(host.Device.IsConnected);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task WhenNoBlockIsConfiguredAndADefinitionFileIsInvalid_ThenItIsOnlyLogged()
    {
        // Arrange
        using var definitions = new TemporaryDefinitionsFolder();
        definitions.WriteBlockFile("broken.json", "{ not json");
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        var logger = new RecordingLogger<SunSpecDevice>();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.ModelDefinitionsPath = definitions.ModelsDirectory, logger);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Status == ServiceStatus.Running && host.Device.Units.ContainsKey(1), WaitTimeout, message: "The device should connect.");
        Assert.Contains(logger.Warnings, message => message.Contains("broken.json", StringComparison.Ordinal));
        Assert.DoesNotContain("broken.json", host.Device.StatusMessage ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenValuesAreCleared_ThenBlockValuesAreClearedAndItsStringsKept()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        ServeBattery(server, stateOfEnergy: 55.5f, power: 1200f);
        server.WriteRegisters(BlockAddress, [0x5345, 0x4247]);
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.Blocks = [Battery1];
            device.RequestTimeout = TimeSpan.FromMilliseconds(300);
            device.MinimumReconnectBackOffDelay = TimeSpan.FromMilliseconds(300);
            device.MinimumValueExpiry = TimeSpan.FromSeconds(1);
        });
        await AsyncTestHelpers.WaitUntilAsync(() => GetBlock(host.Device) is { } block && GetValue(block, "StateOfEnergy") is 0.555m, WaitTimeout, message: "The block should be read.");
        var block = GetBlock(host.Device)!;
        var manufacturer = GetValue(block, "Manufacturer");
        Assert.False(string.IsNullOrEmpty(manufacturer as string));

        // Act
        server.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.AreValuesCleared && GetValue(block, "StateOfEnergy") is null, WaitTimeout, message: "The block values should be cleared.");
        Assert.Null(GetValue(block, "Power"));
        Assert.Null(GetValue(block, "RatedEnergy"));
        Assert.Equal(manufacturer, GetValue(block, "Manufacturer"));
    }

    [Fact]
    public async Task WhenManufacturerIsSolarEdge_ThenBatteryBlocksAreSuggestedWithoutReadingThem()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.SuggestedBlocks.Length == 2, WaitTimeout, message: "The battery blocks should be suggested.");
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.StatusMessage?.Contains("known blocks", StringComparison.Ordinal) == true, WaitTimeout, message: "The status should mention the suggestions.");
        Assert.DoesNotContain(server.Requests, request => request.Address >= 57344);
    }
}
