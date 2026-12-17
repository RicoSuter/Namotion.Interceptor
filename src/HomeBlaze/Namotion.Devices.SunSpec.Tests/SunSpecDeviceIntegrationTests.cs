using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Energy;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.SunSpec.Blocks;
using Namotion.Devices.SunSpec.Models;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;

namespace Namotion.Devices.SunSpec.Tests;

[Trait("Category", "Integration")]
[Collection(SunSpecIntegrationCollection.Name)]
public class SunSpecDeviceIntegrationTests
{
    // The longest read the discovery of CreatePollStallingChain sends: the common model with 65 registers.
    private const int LongestDiscoveryRead = 65;

    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    private static SunSpecTestChain CreateSolarEdgeChain() => new SunSpecTestChain()
        .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge", ["Md"] = "SE-NX20K", ["Vr"] = "4.20.1", ["SN"] = "7E1A2B3C", ["DA"] = 1 }, length: 65)
        .AddModel(103, new Dictionary<string, object?>
        {
            ["W"] = 1500, ["W_SF"] = 0, ["WH"] = 123456, ["WH_SF"] = 0, ["Hz"] = 5000, ["Hz_SF"] = -2, ["TmpCab"] = 4520, ["Tmp_SF"] = -2
        })
        .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge", ["Md"] = "Backup Interface", ["SN"] = "M1" }, length: 65)
        .AddModel(203, new Dictionary<string, object?> { ["W"] = -800, ["W_SF"] = 0, ["TotWhImp"] = 1000, ["TotWhExp"] = 2000, ["TotWh_SF"] = 0, ["Hz"] = 5001, ["Hz_SF"] = -2 })
        .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge", ["Md"] = "Meter", ["SN"] = "M2" }, length: 65)
        .AddModel(203, new Dictionary<string, object?> { ["W"] = 300, ["W_SF"] = 0 });

    private static SunSpecInverter? GetInverter(SunSpecDevice device)
        => device.Units.GetValueOrDefault(1)?.Devices.FirstOrDefault()?.Models.OfType<SunSpecInverter>().FirstOrDefault();

    // Discovery reads each model of this chain on its own, at most 65 registers, while polling reads the whole chain in
    // one request; a silent range for longer reads therefore stalls only the initial load and the polls.
    private static (SunSpecTestChain Chain, int InverterBodyStart, int InverterBodyEnd) CreatePollStallingChain(int power = 1500)
    {
        var chain = new SunSpecTestChain()
            .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge", ["Md"] = "SE-NX20K", ["DA"] = 1 }, length: 65);
        var inverterAddress = chain.NextAddress;
        chain.AddModel(103, new Dictionary<string, object?> { ["W"] = power, ["W_SF"] = 0 });
        return (chain, inverterAddress + 2, chain.NextAddress);
    }

    private static Task<HostedSunSpecDevice> StartWithShortTimeoutsAsync(int port, Action<SunSpecDevice>? configure = null)
        => HostedSunSpecDevice.StartAsync(port, device =>
        {
            device.RequestTimeout = TimeSpan.FromMilliseconds(300);
            device.MinimumReconnectBackOffDelay = TimeSpan.FromMilliseconds(300);
            configure?.Invoke(device);
        });

    // Advances the clock while the device waits to reconnect, so a delay that holds on the clock passes; returns true
    // so it can lead a wait condition. A timer the device creates after an advance needs a later advance, which the
    // repeated wait condition provides.
    private static bool AdvanceWhileWithoutSource(SunSpecDevice device, FakeTimeProvider clock, TimeSpan step)
    {
        var stepCount = 0;
        return AdvanceWhileWithoutSource(device, clock, step, ref stepCount);
    }

    // Like the overload above, and counts the steps it advanced.
    private static bool AdvanceWhileWithoutSource(SunSpecDevice device, FakeTimeProvider clock, TimeSpan step, ref int stepCount)
    {
        if (!device.HasSource)
        {
            clock.Advance(step);
            stepCount++;
        }

        return true;
    }

    private static Task<HostedSunSpecDevice> StartWithShortValueExpiryAsync(int port, Action<SunSpecDevice>? configure = null)
        => StartWithShortTimeoutsAsync(port, device =>
        {
            device.MinimumValueExpiry = TimeSpan.FromSeconds(1);
            configure?.Invoke(device);
        });

    private static SunSpecAcMeter? GetMeter(SunSpecDevice device)
        => device.Units.GetValueOrDefault(1)?.Devices.ElementAtOrDefault(1)?.Models.OfType<SunSpecAcMeter>().FirstOrDefault();

    // The reads of CreatePollStallingChain longer than any discovery read: the initial load and the polls.
    private static int CountChainReads(SunSpecTestServer server)
        => server.Requests.Count(request => request.Quantity > LongestDiscoveryRead);

    [Fact]
    public async Task WhenSolarEdgeLayoutIsServed_ThenInverterAndMetersAreDiscoveredAndRead()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(device)?.MeasuredPower == -1500m, WaitTimeout, message: "The inverter should be read.");
        var devices = device.Units[1].Devices;
        Assert.Equal(3, devices.Length);
        Assert.Equal("SolarEdge SE-NX20K", devices[0].Title);
        Assert.Equal("4.20.1", devices[0].SoftwareVersion);
        var inverter = GetInverter(device)!;
        Assert.Equal(40069, inverter.BaseAddress);
        Assert.Equal(123456m, inverter.TotalExportedEnergy);
        Assert.Equal(50m, inverter.ElectricalFrequency);
        Assert.Equal(45.2m, inverter.Temperature);
        var meter = Assert.IsType<SunSpecAcMeter>(Assert.Single(devices[1].Models));
        await AsyncTestHelpers.WaitUntilAsync(() => meter.MeasuredPower == -800m, WaitTimeout, message: "The meter should be read.");
        Assert.Equal(1000m, meter.TotalImportedEnergy);
        Assert.Equal(40295, devices[2].Common!.BaseAddress);
        await AsyncTestHelpers.WaitUntilAsync(() => device.Status == ServiceStatus.Running, WaitTimeout, message: "The device should be running.");
    }

    [Fact]
    public async Task WhenSeveralUnitIdsAreConfigured_ThenEachIsDiscoveredOverOneConnection()
    {
        // Arrange
        using var server = new SunSpecTestServer(1, 2);
        var batteryChain = new SunSpecTestChain()
            .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Battery" })
            .AddModel(713, new Dictionary<string, object?> { ["SoC"] = 455, ["Pct_SF"] = -1 });
        server.Start((1, CreateSolarEdgeChain()), (2, batteryChain));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.UnitIds = [1, 2]);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.Units.GetValueOrDefault(2)?.Devices[0].Models.OfType<IBatteryState>().FirstOrDefault()?.BatteryLevel == 0.455m,
            WaitTimeout,
            message: "The battery on unit 2 should be read.");
        Assert.NotNull(GetInverter(device));
        Assert.Equal(1, server.ConnectionCount);
    }

    [Fact]
    public async Task WhenConnectRequestDelayIsSet_ThenTheInverterIsStillRead()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.ConnectRequestDelay = TimeSpan.FromMilliseconds(20));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
    }

    [Fact]
    public async Task WhenValueAndScaleFactorChangeTogether_ThenNoTornValueIsPublished()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");
        var inverter = GetInverter(host.Device)!;

        var observedPowers = new ConcurrentQueue<decimal?>();
        using var subscription = host.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, inverter) && change.Property.Name == nameof(SunSpecInverter.W))
            .Subscribe(change => observedPowers.Enqueue(change.GetNewValue<decimal?>()));

        // Act: W at offset 14 and W_SF at offset 15 change in one write, from 1500 * 10^0 to 16000 * 10^-1.
        server.WriteRegisters(40069 + 14, [16000, unchecked((ushort)-1)]);

        // Assert
        // Waits for the published change rather than the property, which is set before its change is published.
        await AsyncTestHelpers.WaitUntilAsync(() => observedPowers.Contains(1600m), WaitTimeout, message: "The new power should be published.");

        // A subscription installed while the initial 1500 was being written still receives it; 1500 is the old
        // consistent value, while a torn one would be 16000 or 150.
        Assert.Equal(new decimal?[] { 1600m }, observedPowers.SkipWhile(power => power == 1500m));
    }

    [Fact]
    public async Task WhenPySunSpecDerDumpIsServed_ThenSixtyFourBitEnergyIsRead()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, SunSpecFixtures.LoadPySunSpec("device_1547.json", [1, 701], "VL3N")));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);

        // Assert
        SunSpecDerAcMeasurement? GetMeasurement() => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecDerAcMeasurement>().FirstOrDefault();
        await AsyncTestHelpers.WaitUntilAsync(() => GetMeasurement()?.TotWhInj == 150000m, WaitTimeout, message: "The 64-bit energy should be read.");
        var measurement = GetMeasurement()!;
        Assert.Equal(9800m, measurement.W);
        Assert.Equal(60.01m, measurement.Hz);
        Assert.Equal(55m, measurement.TmpCab);
    }

    [Fact]
    public async Task WhenPySunSpecCurveDumpIsServed_ThenRepeatingGroupsArePercentages()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, SunSpecFixtures.LoadPySunSpec("inverter_123.json", [1, 129])));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);

        // Assert
        SunSpecModel129? GetCurves() => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecModel129>().FirstOrDefault();
        await AsyncTestHelpers.WaitUntilAsync(() => GetCurves()?.Curve.FirstOrDefault()?.V1 == 0.88m, WaitTimeout, message: "The curve points should be read.");
        var curves = GetCurves()!;
        Assert.Equal(4, curves.Curve.Length);
        Assert.Equal(TimeSpan.FromSeconds(2), curves.Curve[0].Tms1);
    }

    [Fact]
    public async Task WhenModuleScaleFactorsLiveOnTheModel_ThenModulesAreScaledThroughTheProvider()
    {
        // Arrange
        var modules = new[]
        {
            new Dictionary<string, object?> { ["DCA"] = 1234 },
            new Dictionary<string, object?> { ["DCA"] = 567 }
        };
        var chain = new SunSpecTestChain()
            .AddModel(1, length: 65)
            .AddModel(103)
            .AddModel(160, new Dictionary<string, object?> { ["DCA_SF"] = -2, ["N"] = 2, ["module"] = modules });
        using var server = new SunSpecTestServer();
        server.Start((1, chain));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);

        // Assert
        SunSpecMppt? GetMppt() => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecMppt>().FirstOrDefault();
        await AsyncTestHelpers.WaitUntilAsync(() => GetMppt()?.Module.LastOrDefault()?.DCA == 5.67m, WaitTimeout, message: "The modules should be scaled.");
        Assert.Equal(12.34m, GetMppt()!.Module[0].DCA);
    }

    [Fact]
    public async Task WhenChainChangesWhileConnected_ThenTheNewChainIsDiscovered()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain().AddModel(1, length: 65).AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 })));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");

        // Act
        server.WriteChain(new SunSpecTestChain().AddModel(1, length: 65).AddModel(203, new Dictionary<string, object?> { ["W"] = 300, ["W_SF"] = 0 }));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecAcMeter>().FirstOrDefault()?.MeasuredPower == 300m,
            WaitTimeout,
            message: "The changed chain should be discovered and read.");
        Assert.Null(GetInverter(host.Device));
    }

    [Fact]
    public async Task WhenAPolledModelIdIsZero_ThenTheChainIsNotDiscoveredAgain()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain().AddModel(1, length: 65).AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 })));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");
        var discoveryCount = host.Device.DiscoveryCount;

        // Act: the ID register of model 103 follows model 1 (ID, length and 65 registers from 40002).
        server.WriteRegisters(40069, [0]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.ModelIdRegister == 0, WaitTimeout, message: "The zero should be polled.");

        // Assert: the status loop checks the chain every second.
        var rediscovery = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => host.Device.DiscoveryCount > discoveryCount, TimeSpan.FromSeconds(3)));
        Assert.NotNull(rediscovery);
    }

    [Fact]
    public async Task WhenAPolledModelIdIsZero_ThenItsValuesAreNullUntilTheIdIsBack()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain().AddModel(1, length: 65).AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 })));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");

        // Act
        server.WriteRegisters(40069, [0]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W is null, WaitTimeout, message: "The values should be null while the ID is zero.");
        server.WriteRegisters(40069, [103]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The values should be back with the ID.");
    }

    [Fact]
    public async Task WhenTheCommonModelAnswersZerosWhileRestarting_ThenItsTextPointsAndTheTitleStay()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Common?.DA == 1, WaitTimeout, message: "The common model should be read.");
        var device = host.Device.Units[1].Devices[0];
        var textChanges = new ConcurrentQueue<string?>();
        using var subscription = host.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, device.Common) && change.Property.Name is "Mn" or "Md" or "SN")
            .Subscribe(change => textChanges.Enqueue(change.GetNewValue<string?>()));

        // Act: the ID register at 40002 and the 65 registers of the common model answer zeros.
        server.WriteRegisters(40002, new ushort[67]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => device.Common?.DA is null, WaitTimeout, message: "The common model's numbers should be null.");
        Assert.Equal("SolarEdge", device.Common!.Mn);
        Assert.Equal("7E1A2B3C", device.Common.SN);
        Assert.Equal("SolarEdge SE-NX20K", device.Title);
        Assert.Empty(textChanges);
    }

    [Fact]
    public async Task WhenAGatewayStopsReachingOneUnit_ThenItsMeasurementsAreNullWhileTheOtherUnitKeepsItsValues()
    {
        // Arrange
        using var server = new SunSpecTestServer(1, 2);
        server.Start(
            (1, new SunSpecTestChain()
                .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Vendor", ["Md"] = "Inverter" }, length: 65)
                .AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 })),
            (2, new SunSpecTestChain()
                .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Vendor", ["Md"] = "Meter" }, length: 65)
                .AddModel(203, new Dictionary<string, object?> { ["W"] = -800, ["W_SF"] = 0 })));
        await using var host = await StartWithShortValueExpiryAsync(server.Port, device => device.UnitIds = [1, 2]);
        SunSpecAcMeter? GetUnitMeter() => host.Device.Units.GetValueOrDefault(2)?.Devices.FirstOrDefault()?.Models.OfType<SunSpecAcMeter>().FirstOrDefault();
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W == 1500m && GetUnitMeter()?.W == -800m, message: "Both units should be read.");
        var inverter = GetInverter(host.Device)!;
        var meter = GetUnitMeter()!;
        var inverterPowers = new ConcurrentQueue<decimal?>();
        using var subscription = host.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, inverter) && change.Property.Name == nameof(SunSpecInverter.W))
            .Subscribe(change => inverterPowers.Enqueue(change.GetNewValue<decimal?>()));

        // Act
        server.SetUnitException(2, FluentModbus.ModbusExceptionCode.GatewayTargetDeviceFailedToRespond);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => meter.W is null, message: "The meter's measurements should be null.");
        Assert.Equal(1500m, inverter.W);
        Assert.DoesNotContain(null, inverterPowers);
        Assert.Equal("Vendor", host.Device.Units[2].Devices[0].Common?.Mn);
        Assert.True(host.Device.HasSource);
        Assert.False(host.Device.AreValuesCleared);
    }

    [Fact]
    public async Task WhenDeviceReconnects_ThenUnchangedModelsAreKept()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.IsConnected && GetInverter(host.Device) is not null, WaitTimeout, message: "The inverter should be discovered.");
        var inverter = GetInverter(host.Device);

        // Act
        server.Stop();
        await AsyncTestHelpers.WaitUntilAsync(() => !host.Device.IsConnected, WaitTimeout, message: "The device should notice the lost connection.");
        server.Start((1, CreateSolarEdgeChain()));

        // Assert: the device reconnects after the first reconnect delay (10 s by default).
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.IsConnected, TimeSpan.FromSeconds(60), message: "The device should reconnect.");
        Assert.Same(inverter, GetInverter(host.Device));
    }

    [Fact]
    public async Task WhenPollsTimeOutAfterEachDiscovery_ThenTheReconnectDelayGrows()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        var (chain, inverterBodyStart, inverterBodyEnd) = CreatePollStallingChain();
        using var server = new SunSpecTestServer { SilenceDuration = TimeSpan.FromSeconds(1) };
        server.Start((1, chain));
        await using var host = await StartWithShortTimeoutsAsync(server.Port, device => device.Clock = clock);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
        var discoveryCount = host.Device.DiscoveryCount;

        // Act: each delay holds until the clock passes it.
        server.SetSilentRange(inverterBodyStart, inverterBodyEnd, minimumQuantity: LongestDiscoveryRead + 1);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, message: "The poll should time out.");
        var firstDelay = host.Device.ReconnectBackOffDelay;
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, firstDelay) && host.Device.ReconnectBackOffDelay > firstDelay,
            message: "The delay should grow after the next timeout.");

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(300), firstDelay);
        Assert.True(host.Device.DiscoveryCount > discoveryCount, "The device should have discovered the chain again between the timeouts.");
    }

    [Fact]
    public async Task WhenPollsSucceedAgainAfterTimeouts_ThenTheReconnectDelayIsReset()
    {
        // Arrange
        var (chain, inverterBodyStart, inverterBodyEnd) = CreatePollStallingChain();
        using var server = new SunSpecTestServer { SilenceDuration = TimeSpan.FromSeconds(1) };
        server.Start((1, chain));
        await using var host = await StartWithShortTimeoutsAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");
        server.SetSilentRange(inverterBodyStart, inverterBodyEnd, minimumQuantity: LongestDiscoveryRead + 1);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, WaitTimeout, message: "The poll should time out.");

        // Act
        server.ClearSilentRanges();
        server.WriteChain(CreatePollStallingChain(power: 2500).Chain);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W == 2500m && host.Device.ReconnectBackOffDelay == TimeSpan.Zero,
            WaitTimeout,
            message: "The delay should be reset once polls succeed again.");
    }

    [Fact]
    public async Task WhenEveryPollFailsAfterADiscovery_ThenTheReconnectDelayIsNotReset()
    {
        // Arrange: the device answers the discovery, which reads each model on its own, and answers the initial load
        // and every poll, which read the chain in one request, busy. The source after the first one that delivered no
        // data has no values left to clear, so it stays connected.
        var clock = new FakeTimeProvider();
        var (chain, inverterBodyStart, inverterBodyEnd) = CreatePollStallingChain();
        using var server = new SunSpecTestServer();
        server.Start((1, chain));
        await using var host = await StartWithShortValueExpiryAsync(server.Port, device => device.Clock = clock);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
        server.SetBusyRange(inverterBodyStart, inverterBodyEnd, minimumQuantity: LongestDiscoveryRead + 1);
        var valueExpiry = SunSpecDevice.GetValueExpiry(HostedSunSpecDevice.TestPollingInterval, host.Device.MinimumValueExpiry);
        await AsyncTestHelpers.WaitUntilAsync(
            () =>
            {
                if (host.Device.HasSource)
                {
                    clock.Advance(valueExpiry);
                }

                return host.Device.ReconnectBackOffDelay > TimeSpan.Zero;
            },
            message: "The source that delivers no data should end and back off.");
        var firstDelay = host.Device.ReconnectBackOffDelay;
        var discoveryCount = host.Device.DiscoveryCount;
        var chainReadCount = CountChainReads(server);

        // The third chain read of the next source starts after its initial load and its first poll failed.
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, firstDelay) &&
                  host.Device.DiscoveryCount > discoveryCount && CountChainReads(server) >= chainReadCount + 3,
            message: "The next source should discover the chain and fail its initial load and its polls.");

        // Act
        server.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > firstDelay, message: "The lost connection should back off longer.");
        Assert.Equal(firstDelay * 2, host.Device.ReconnectBackOffDelay);
    }

    [Fact]
    public async Task WhenTheFirstConnectTimesOutAndTheNextSucceeds_ThenTheReconnectDelayIsResetOncePolled()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        var stall = await server.StallConnectsAsync();
        await using var host = await StartWithShortTimeoutsAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, WaitTimeout, message: "The first connect should time out and back off.");

        // Act
        stall.Dispose();
        server.Start((1, CreateSolarEdgeChain()));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Status == ServiceStatus.Running && GetInverter(host.Device)?.W == 1500m && host.Device.ReconnectBackOffDelay == TimeSpan.Zero,
            WaitTimeout,
            message: "The device should connect, read and reset the delay.");
        Assert.Equal(1, host.Device.DiscoveryCount);
    }

    [Fact]
    public async Task WhenTheConnectionIsLostAfterADiscovery_ThenTheReconnectDelayGrows()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortTimeoutsAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");

        // Act
        server.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, WaitTimeout, message: "The lost connection should back off.");
        var firstDelay = host.Device.ReconnectBackOffDelay;
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > firstDelay, WaitTimeout, message: "The delay should grow after the next failure.");
    }

    [Fact]
    public async Task WhenReconnectsAreRefusedAfterADiscovery_ThenTheReconnectDelayGrows()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortTimeoutsAsync(server.Port, device => device.Clock = clock);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");

        // Act: the server stays stopped, so every later source is refused before its own discovery. Each delay holds
        // until the clock passes it.
        server.Stop();
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, message: "The lost connection should back off.");
        var firstDelay = host.Device.ReconnectBackOffDelay;
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, firstDelay) && host.Device.ReconnectBackOffDelay > firstDelay,
            message: "The refused reconnect should back off longer.");
        var secondDelay = host.Device.ReconnectBackOffDelay;

        // Assert
        Assert.Equal(TimeSpan.FromMilliseconds(300), firstDelay);
        Assert.Equal(firstDelay * 2, secondDelay);
    }

    [Fact]
    public async Task WhenTheConnectionIsRefusedBeforeAnyDiscovery_ThenTheReconnectDelayGrows()
    {
        // Arrange: the server is never started, so nothing listens on its port.
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer();

        // Act: each delay holds until the clock passes it.
        await using var host = await StartWithShortTimeoutsAsync(server.Port, device => device.Clock = clock);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, message: "The refused connection should back off.");
        var firstDelay = host.Device.ReconnectBackOffDelay;
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, firstDelay) && host.Device.ReconnectBackOffDelay > firstDelay,
            message: "The next refused connection should back off longer.");

        // Assert
        Assert.Equal(host.Device.MinimumReconnectBackOffDelay, firstDelay);
        Assert.Equal(firstDelay * 2, host.Device.ReconnectBackOffDelay);
        Assert.Equal(0, host.Device.DiscoveryCount);
    }

    [Fact]
    public async Task WhenEveryConnectFails_ThenEachBackOffWaitHasOneAttempt()
    {
        // Arrange: a listener that accepts every connection and closes it at once, so each connect fails its discovery.
        var clock = new FakeTimeProvider();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var connectionCount = 0;
        var acceptLoop = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    Interlocked.Increment(ref connectionCount);
                }
            }
            catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
            {
                // The listener stopped.
            }
        });

        try
        {
            await using var host = await StartWithShortTimeoutsAsync(((IPEndPoint)listener.LocalEndpoint).Port, device => device.Clock = clock);
            await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, message: "The failed connect should back off.");
            var firstDelay = host.Device.ReconnectBackOffDelay;

            // Act: the fourth failure follows the third wait.
            await AsyncTestHelpers.WaitUntilAsync(
                () => AdvanceWhileWithoutSource(host.Device, clock, firstDelay) && host.Device.ReconnectBackOffDelay == firstDelay * 8,
                message: "The device should wait three times and fail a fourth time.");

            // Assert
            Assert.Equal(4, Volatile.Read(ref connectionCount));
        }
        finally
        {
            listener.Dispose();
            await acceptLoop;
        }
    }

    [Fact]
    public async Task WhenTheDeviceAnswersBusyDuringDiscovery_ThenTheReconnectDelayGrows()
    {
        // Arrange: the marker read is answered with exception 6 (server busy).
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer();
        server.SetBusyRange(40000, 40002);
        server.Start((1, CreateSolarEdgeChain()));

        // Act: each delay holds until the clock passes it.
        await using var host = await StartWithShortTimeoutsAsync(server.Port, device => device.Clock = clock);
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, message: "The busy answer should back off.");
        var firstDelay = host.Device.ReconnectBackOffDelay;
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, firstDelay) && host.Device.ReconnectBackOffDelay > firstDelay,
            message: "The next busy answer should back off longer.");

        // Assert
        Assert.Equal(host.Device.MinimumReconnectBackOffDelay, firstDelay);
        Assert.Equal(firstDelay * 2, host.Device.ReconnectBackOffDelay);
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.StatusMessage?.StartsWith("The device answered with Modbus exception 6; next attempt in ", StringComparison.Ordinal) == true,
            message: "The status should name the exception code.");
    }

    [Fact]
    public async Task WhenAPollIsAnsweredBusy_ThenTheSourceIsNotEnded()
    {
        // Arrange
        var (chain, inverterBodyStart, inverterBodyEnd) = CreatePollStallingChain();
        using var server = new SunSpecTestServer();
        server.Start((1, chain));
        await using var host = await StartWithShortTimeoutsAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
        var chainReadCount = CountChainReads(server);

        // Act: only the polls read more registers than any discovery read.
        server.SetBusyRange(inverterBodyStart, inverterBodyEnd, minimumQuantity: LongestDiscoveryRead + 1);
        await AsyncTestHelpers.WaitUntilAsync(() => CountChainReads(server) >= chainReadCount + 3, message: "The polls should be answered busy.");

        // Assert: the status loop checks the source every second.
        var sourceEnd = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero || !host.Device.HasSource, TimeSpan.FromSeconds(3)));
        Assert.IsType<TimeoutException>(sourceEnd);
    }

    [Fact]
    public async Task WhenTheConfigurationChangesDuringABackOffWait_ThenTheDeviceConnectsAtOnceWithTheDelayReset()
    {
        // Arrange: the clock never moves, so only the configuration change can end the wait.
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer();
        await using var host = await StartWithShortTimeoutsAsync(server.Port, device => device.Clock = clock);
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.ReconnectBackOffDelay > TimeSpan.Zero && !host.Device.HasSource, message: "The refused connection should back off.");
        server.Start((1, CreateSolarEdgeChain()));

        // Act
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W == 1500m && host.Device.ReconnectBackOffDelay == TimeSpan.Zero,
            message: "The device should connect at once with the delay reset.");
    }

    [Fact]
    public async Task WhenTheConfigurationChangesWhileConnected_ThenTheSourceRestartsWithoutAStatusRefresh()
    {
        // Arrange: the status never refreshes, so only disposing the status timer can end the status loop's wait.
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortTimeoutsAsync(server.Port, device => device.StatusRefreshInterval = Timeout.InfiniteTimeSpan);
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W == 1500m && host.Device.HasStatusTimer, WaitTimeout, message: "The inverter should be read.");
        var discoveryCount = host.Device.DiscoveryCount;

        // Act
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.DiscoveryCount > discoveryCount, WaitTimeout, message: "The change should restart the source.");
    }

    [Fact]
    public async Task WhenTheConfigurationChangesWhileASourceStarts_ThenTheSourceRestarts()
    {
        // Arrange: each source start logs the invalid file, and the status never refreshes, so only the check of the
        // signal before the first status wait sees a change made before the status timer exists.
        using var definitions = new TemporaryDefinitionsFolder();
        definitions.WriteBlockFile("broken.json", "{ not json");
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        var logger = new StallingLogger<SunSpecDevice>("broken.json");
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.ModelDefinitionsPath = definitions.ModelsDirectory;
            device.StatusRefreshInterval = Timeout.InfiniteTimeSpan;
        }, logger);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");

        // Act: the first change restarts the source, which stalls while it starts; the second change lands there.
        int startCount;
        try
        {
            var stalled = logger.StallNextAsync();
            await host.Device.ApplyConfigurationAsync(CancellationToken.None);
            await stalled.WaitAsync(WaitTimeout);
            startCount = logger.Count;
            await host.Device.ApplyConfigurationAsync(CancellationToken.None);
        }
        finally
        {
            logger.Release();
        }

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => logger.Count > startCount, WaitTimeout, message: "The change made while the source started should restart it.");
    }

    [Fact]
    public async Task WhenTheStatusTimerIsDisposedWithoutAPendingChange_ThenTheSourceKeepsRunning()
    {
        // Arrange: each source start logs the invalid file before its status loop publishes a timer, and the status never
        // refreshes, so only the disposal ends the status loop's wait.
        using var definitions = new TemporaryDefinitionsFolder();
        definitions.WriteBlockFile("broken.json", "{ not json");
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        var logger = new StallingLogger<SunSpecDevice>("broken.json");
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.ModelDefinitionsPath = definitions.ModelsDirectory;
            device.StatusRefreshInterval = Timeout.InfiniteTimeSpan;
        }, logger);
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W == 1500m && host.Device.HasStatusTimer, WaitTimeout, message: "The inverter should be read.");
        var startCount = logger.Count;

        // Act: a change whose signal was consumed elsewhere disposes the timer with no signal pending.
        host.Device.DisposeStatusTimer();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.HasStatusTimer, WaitTimeout, message: "The status loop should publish a replacement timer, which the next change disposes.");
        Assert.Equal(startCount, logger.Count);
    }

    [Fact]
    public async Task WhenRefusedAfterADiscovery_ThenTheStatusNamesTheNextAttempt()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortTimeoutsAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");

        // Act
        server.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.StatusMessage is { } message &&
                  message.StartsWith("Connection refused: the device may accept only one Modbus TCP client", StringComparison.Ordinal) &&
                  message.Contains("next attempt in", StringComparison.Ordinal),
            WaitTimeout,
            message: "The refused reconnect should name the next attempt.");
    }

    [Fact]
    public async Task WhenTheDeviceIsUnreachableLongerThanTheExpiry_ThenValuesAreCleared()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W == 1500m && GetMeter(host.Device)?.W == -800m && !host.Device.AreValuesCleared,
            WaitTimeout,
            message: "The inverter and meter should be read.");

        // Act
        server.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W is null && host.Device.AreValuesCleared, WaitTimeout, message: "The values should be cleared.");
        var inverter = GetInverter(host.Device)!;
        Assert.Null(inverter.MeasuredPower);
        Assert.Null(inverter.W_SF);
        Assert.Null(inverter.Hz);
        Assert.Null(GetMeter(host.Device)!.W);
    }

    [Fact]
    public async Task WhenAConnectedDeviceAnswersEveryPollWithAnError_ThenTheConnectionIsEndedAndValuesAreCleared()
    {
        // Arrange: like a gateway that stays connected while the device behind it is offline.
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
        var statusMessages = new ConcurrentQueue<string?>();
        using var subscription = host.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, host.Device) && change.Property.Name == nameof(SunSpecDevice.StatusMessage))
            .Subscribe(change => statusMessages.Enqueue(change.GetNewValue<string?>()));

        // Act
        server.SetBusyRange(0, 65536);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W is null && host.Device.AreValuesCleared, message: "The values should be cleared.");
        Assert.Contains(statusMessages, message => message?.StartsWith("The device delivered no data for 1 seconds; next attempt in ", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task WhenValuesAreCleared_ThenStringPointsAndModelIdsAreKept()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");
        var device = host.Device.Units[1].Devices[0];

        // Act
        server.Stop();
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.AreValuesCleared && GetInverter(host.Device)?.W is null, WaitTimeout, message: "The values should be cleared.");

        // Assert
        Assert.Equal("SolarEdge", device.Common!.Mn);
        Assert.Equal("SE-NX20K", device.Common.Md);
        Assert.Equal("SolarEdge SE-NX20K", device.Title);
        Assert.Equal((ushort)103, GetInverter(host.Device)!.ModelIdRegister);
        Assert.Equal((ushort)1, device.Common.ModelIdRegister);
    }

    [Fact]
    public async Task WhenValuesAreCleared_ThenRepeatingGroupValuesAreClearedToo()
    {
        // Arrange
        var modules = new[]
        {
            new Dictionary<string, object?> { ["DCA"] = 1234 },
            new Dictionary<string, object?> { ["DCA"] = 567 }
        };
        var chain = new SunSpecTestChain()
            .AddModel(1, length: 65)
            .AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 })
            .AddModel(160, new Dictionary<string, object?> { ["DCA_SF"] = -2, ["N"] = 2, ["module"] = modules });
        using var server = new SunSpecTestServer();
        server.Start((1, chain));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        SunSpecMppt? GetMppt() => host.Device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecMppt>().FirstOrDefault();
        await AsyncTestHelpers.WaitUntilAsync(() => GetMppt()?.Module.LastOrDefault()?.DCA == 5.67m, WaitTimeout, message: "The modules should be read.");

        // Act
        server.Stop();

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.AreValuesCleared && GetInverter(host.Device)?.W is null, WaitTimeout, message: "The values should be cleared.");
        var mppt = GetMppt()!;
        Assert.Null(mppt.DCA_SF);
        Assert.All(mppt.Module, module => Assert.Null(module.DCA));
    }

    [Fact]
    public async Task WhenTheDeviceAnswersAgainAfterClearing_ThenAllValuesAreBack()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");
        server.Stop();
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.AreValuesCleared && GetInverter(host.Device)?.W is null, WaitTimeout, message: "The values should be cleared.");

        // Act: the same chain keeps the model subjects and every raw register value.
        server.Start((1, CreateSolarEdgeChain()));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W == 1500m && GetMeter(host.Device)?.W == -800m && !host.Device.AreValuesCleared,
            WaitTimeout,
            message: "The values should be back.");
        var inverter = GetInverter(host.Device)!;
        Assert.Equal((short)0, inverter.W_SF);
        Assert.Equal(50m, inverter.Hz);
        Assert.Equal(45.2m, inverter.Temperature);
    }

    [Fact]
    public async Task WhenAPlannedRediscoveryReconnectsAfterTheValueExpiry_ThenValuesAreNotCleared()
    {
        // Arrange: unit 2 is missing, so a rediscovery is due once the clock passes the first rediscovery interval. Its
        // reconnect delay is longer than the value expiry, so the values would expire while no source exists.
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.UnitIds = [1, 2];
            device.MinimumRediscoveryInterval = TimeSpan.Zero;
            device.RediscoveryReconnectDelay = TimeSpan.FromMinutes(2);
            device.Clock = clock;
        });
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
        var inverter = GetInverter(host.Device)!;
        var discoveryCount = host.Device.DiscoveryCount;
        var observedPowers = new ConcurrentQueue<decimal?>();
        using var subscription = host.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, inverter) && change.Property.Name == nameof(SunSpecInverter.W))
            .Subscribe(change => observedPowers.Enqueue(change.GetNewValue<decimal?>()));
        var valueExpiry = SunSpecDevice.GetValueExpiry(HostedSunSpecDevice.TestPollingInterval, host.Device.MinimumValueExpiry);

        // Act: the rediscovery is due, and the clock passes the value expiry and then the reconnect delay.
        clock.Advance(TimeSpan.FromSeconds(1));
        // A step below the expiry, so a step that lands just after the next source started cannot expire it.
        var step = valueExpiry / 2;
        var stepsWithoutSource = 0;
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, step, ref stepsWithoutSource) &&
                  host.Device.DiscoveryCount > discoveryCount && host.Device.HasSource,
            message: "The planned rediscovery should reconnect and discover again.");
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.IsConnected && inverter.W == 1500m, message: "The inverter should be read after the rediscovery.");

        // Assert
        Assert.True(stepsWithoutSource * step > valueExpiry, "The clock should have passed the value expiry while no source existed.");
        Assert.DoesNotContain(null, observedPowers);
        Assert.False(host.Device.AreValuesCleared);
    }

    [Fact]
    public async Task WhenTheDeviceIsGoneAfterAPlannedRediscovery_ThenTheFirstRefusalBacksOff()
    {
        // Arrange: unit 2 is missing, so a rediscovery is due once the clock passes the first rediscovery interval.
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.UnitIds = [1, 2];
            device.MinimumRediscoveryInterval = TimeSpan.Zero;
            device.RediscoveryReconnectDelay = TimeSpan.FromSeconds(20);
            device.Clock = clock;
        });
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
        clock.Advance(TimeSpan.FromSeconds(1));
        await AsyncTestHelpers.WaitUntilAsync(() => !host.Device.HasSource, message: "The planned rediscovery should release the source.");

        // Act: the device is gone, so the source after the rediscovery is refused.
        server.Stop();
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, TimeSpan.FromSeconds(5)) && host.Device.ReconnectBackOffDelay > TimeSpan.Zero,
            message: "The refused source after the rediscovery should back off.");

        // Assert
        Assert.Equal(host.Device.MinimumReconnectBackOffDelay, host.Device.ReconnectBackOffDelay);
    }

    [Fact]
    public async Task WhenADiscoveryFindsNoUnit_ThenTheSourceIsNotEndedForDeliveringNoData()
    {
        // Arrange
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        // The rediscovery of the missing unit is pushed past the step below, so only the no-data rule could end the source.
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.MinimumRediscoveryInterval = TimeSpan.FromHours(1);
            device.Clock = clock;
        });
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, message: "The inverter should be read.");
        server.Stop();
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.ReconnectBackOffDelay > TimeSpan.Zero, message: "The lost connection should back off.");

        // The device comes back answering zeros at 40000, so the next discovery finds no unit.
        server.Start();
        server.AllowRange(40000, 40002);
        await AsyncTestHelpers.WaitUntilAsync(
            () => AdvanceWhileWithoutSource(host.Device, clock, TimeSpan.FromSeconds(5)) &&
                  host.Device.HasSource && host.Device.StatusMessage == "No SunSpec unit found: no \"SunS\" marker at 40000",
            message: "The device should connect and find no unit.");
        var valueExpiry = SunSpecDevice.GetValueExpiry(HostedSunSpecDevice.TestPollingInterval, host.Device.MinimumValueExpiry);

        // Act
        clock.Advance(valueExpiry + TimeSpan.FromSeconds(1));

        // Assert
        var noDataEnd = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(
                () => host.Device.StatusMessage?.StartsWith("The device delivered no data", StringComparison.Ordinal) == true,
                TimeSpan.FromSeconds(3)));
        Assert.IsType<TimeoutException>(noDataEnd);
        Assert.True(host.Device.HasSource);
        Assert.Empty(host.Device.Units);
    }

    [Fact]
    public async Task WhenConfigurationBecomesInvalid_ThenValuesAreCleared()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");

        // Act
        host.Device.UnitIds = [0];
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W is null && host.Device.AreValuesCleared, WaitTimeout, message: "The values should be cleared.");
        Assert.Equal(ServiceStatus.Error, host.Device.Status);
        Assert.Equal("Unit IDs must be between 1 and 247", host.Device.StatusMessage);
    }

    [Fact]
    public async Task WhenNoHostAddressIsConfigured_ThenValuesAreCleared()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");

        // Act
        host.Device.HostAddress = null;
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W is null && host.Device.AreValuesCleared, WaitTimeout, message: "The values should be cleared.");
        Assert.Equal("No host address configured", host.Device.StatusMessage);
    }

    [Fact]
    public async Task WhenASourceCannotConnectAfterAConfigurationChange_ThenValuesAreCleared()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        await using var host = await StartWithShortValueExpiryAsync(server.Port);
        await AsyncTestHelpers.WaitUntilAsync(() => GetInverter(host.Device)?.W == 1500m, WaitTimeout, message: "The inverter should be read.");
        var statusMessages = new ConcurrentQueue<string?>();
        using var subscription = host.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, host.Device) && change.Property.Name == nameof(SunSpecDevice.StatusMessage))
            .Subscribe(change => statusMessages.Enqueue(change.GetNewValue<string?>()));

        // Act: the change starts a source whose connect is refused, so the values expire while it backs off.
        server.Stop();
        await host.Device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => GetInverter(host.Device)?.W is null && host.Device.AreValuesCleared, WaitTimeout, message: "The values should be cleared.");
        Assert.Contains(statusMessages, message => message?.StartsWith("Connection refused: the device may accept only one Modbus TCP client; next attempt in ", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task WhenNoUnitHasAMarker_ThenStatusSaysSo()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.IsConnected && host.Device.StatusMessage == "No SunSpec unit found: no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected)", WaitTimeout, message: "The missing marker should be reported.");
        Assert.Empty(host.Device.Units);
        Assert.Equal(ServiceStatus.Running, host.Device.Status);
    }

    [Fact]
    public async Task WhenConnectionIsRefused_ThenStatusHintsAtTheSingleClientLimit()
    {
        // Arrange: the server is never started, so nothing listens on its port.
        using var server = new SunSpecTestServer();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);

        // Assert: the status names the next attempt once the device backs off.
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Status == ServiceStatus.Error &&
                  host.Device.StatusMessage?.StartsWith("Connection refused: the device may accept only one Modbus TCP client", StringComparison.Ordinal) == true,
            WaitTimeout,
            message: "The refused connection should be reported.");
    }

    [Fact]
    public async Task WhenRegisterDumpIsEnabled_ThenTheChainIsLoggedAsAFixture()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateSolarEdgeChain()));
        var logger = new RecordingLogger<SunSpecDevice>();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.IsRegisterDumpEnabled = true, logger);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => logger.Entries.Any(entry => entry.Message.Contains("\"markerAddress\":40000", StringComparison.Ordinal)),
            WaitTimeout,
            message: "The register dump should be logged.");
        var dump = logger.Entries.First(entry => entry.Message.Contains("\"markerAddress\"", StringComparison.Ordinal)).Message;
        var json = dump[dump.IndexOf('{', StringComparison.Ordinal)..];
        Assert.Equal(CreateSolarEdgeChain().Build(), SunSpecTestChain.FromDump(json).Build());
    }

    [Fact]
    public async Task WhenBlockConfigurationIsInvalid_ThenTheDeviceReportsAnErrorWithoutConnecting()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain().AddModel(1, new Dictionary<string, object?> { ["Mn"] = "SolarEdge" })));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
            device.Blocks = [new SunSpecBlockConfiguration { Name = "Battery1", Definition = "unknown_block", Address = 57600 }]);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => host.Device.Status == ServiceStatus.Error, message: "The device should report the invalid block.");
        Assert.Contains("unknown_block", host.Device.StatusMessage);
        Assert.Empty(server.Requests);
    }
}
