using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using FluentModbus;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.SunSpec.Models;
using Namotion.Devices.SunSpec.Tests.Models;
using Namotion.Devices.SunSpec.Tests.Testing;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Devices.SunSpec.Tests.Discovery;

[Trait("Category", "Integration")]
[Collection(SunSpecIntegrationCollection.Name)]
public class SunSpecDiscoveryTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    private static SunSpecTestChain CreateChain() => new SunSpecTestChain()
        .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Vendor", ["Md"] = "Model" })
        .AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 });

    private static int CountMarkerReads(SunSpecTestServer server, byte unitId)
        => server.Requests.Count(request => request.UnitId == unitId && request.Address == 40000 && request.Quantity == 2);

    [Fact]
    public async Task WhenAConfiguredUnitHasNoMarker_ThenOnlyTheOtherUnitsAreDiscovered()
    {
        // Arrange
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateChain()));
        var logger = new RecordingLogger<SunSpecDevice>();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.UnitIds = [1, 2], logger);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.Units.GetValueOrDefault(1)?.Devices[0].Common?.Mn == "Vendor",
            WaitTimeout,
            message: "Unit 1 should be discovered and read.");
        Assert.Equal([1], device.Units.Keys);
        Assert.Equal(40000, device.Units[1].MarkerAddress);
        Assert.Contains(logger.Warnings, warning => warning.Contains("unit 2 has no \"SunS\" marker", StringComparison.Ordinal));
        Assert.Equal(ServiceStatus.Running, device.Status);
        Assert.Equal("Unit 2 not found: no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected)", device.StatusMessage);
    }

    [Fact]
    public async Task WhenTheMarkerAddressBeforeTheChainIsRejected_ThenTheChainIsFoundAtTheNextOne()
    {
        // Arrange: the chain reader tests cover every marker address; this one covers the device end to end.
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain(50000)
            .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Vendor", ["Md"] = "Model" })
            .AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 })));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.Units.GetValueOrDefault(1)?.Devices[0].Common?.Mn == "Vendor",
            WaitTimeout,
            message: "The chain should be found behind the rejected marker address.");
        Assert.Equal(50000, device.Units[1].MarkerAddress);
        Assert.Null(device.StatusMessage);
    }

    [Fact]
    public async Task WhenTheFirstMarkerAddressAnswersZeros_ThenTheChainAtTheNextAddressIsNotRead()
    {
        // Arrange: 40000 answers zeros like a restarting device, and a valid chain sits at 50000.
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain(50000).AddModel(1)));
        server.AllowRange(40000, 40002);
        var logger = new RecordingLogger<SunSpecDevice>();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, logger: logger);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.StatusMessage == "No SunSpec unit found: no \"SunS\" marker at 40000",
            WaitTimeout,
            message: "The unit should be missing because 40000 answered without the marker.");
        Assert.Empty(device.Units);
        Assert.DoesNotContain(server.Requests, request => request.Address is 50000 or 0);
        Assert.Contains(logger.Warnings, warning => warning.Contains("unit 1 has no \"SunS\" marker at 40000", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheFirstMarkerAddressAnswersAReplyThatDoesNotFit_ThenTheStatusNamesTheAddress()
    {
        // Arrange: the reply to the marker read at 40000 loses its last register, and a valid chain sits at 50000.
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain(50000).AddModel(1)));
        server.AllowRange(40000, 40002);
        server.WriteRegisters(40000, [0x5375, 0x6E53]);
        await using var proxy = new MalformingModbusProxy(server.Port, 40000, 40002);
        var logger = new RecordingLogger<SunSpecDevice>();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(proxy.Port, logger: logger);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.StatusMessage == "No SunSpec unit found: a reply that does not fit at 40000",
            WaitTimeout,
            message: "The unit should be missing because 40000 answered a reply that does not fit.");
        Assert.Empty(device.Units);
        Assert.DoesNotContain(server.Requests, request => request.Address is 50000 or 0);
        Assert.Contains(logger.Warnings, warning => warning.Contains("unit 1 has a reply that does not fit at 40000", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenTheFirstMarkerAddressAnswersOtherData_ThenTheChainAtTheNextAddressIsRead()
    {
        // Arrange: 40000 holds another register map, and the SunSpec chain sits at 50000.
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain(50000)
            .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Vendor", ["Md"] = "Model" })));
        server.AllowRange(40000, 40002);
        server.WriteRegisters(40000, [0x1234, 0x5678]);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.Units.GetValueOrDefault(1)?.Devices[0].Common?.Mn == "Vendor",
            WaitTimeout,
            message: "The chain should be found behind the address with other data.");
        Assert.Equal(50000, device.Units[1].MarkerAddress);
        Assert.Null(device.StatusMessage);
    }

    [Fact]
    public async Task WhenAUnitIsMissingBecauseOfZeros_ThenItIsSearchedAgainOnlyAfterTheRediscoveryInterval()
    {
        // Arrange: unit 2 answers zeros at 40000, like a restarting device.
        var clock = new FakeTimeProvider();
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateChain()));
        server.AllowRange(40000, 40002, unitId: 2);
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.UnitIds = [1, 2];
            device.MinimumRediscoveryInterval = TimeSpan.FromSeconds(60);
            device.RediscoveryReconnectDelay = TimeSpan.Zero;
            device.Clock = clock;
        });
        var device = host.Device;
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.StatusMessage == "Unit 2 not found: no \"SunS\" marker at 40000",
            message: "Unit 1 should be discovered without unit 2.");
        var discoveryCount = device.DiscoveryCount;

        // Act
        clock.Advance(TimeSpan.FromSeconds(59));
        var earlyRediscovery = await Record.ExceptionAsync(() =>
            AsyncTestHelpers.WaitUntilAsync(() => device.DiscoveryCount > discoveryCount, TimeSpan.FromSeconds(3)));
        var markerReadsBeforeInterval = CountMarkerReads(server, unitId: 2);
        clock.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.IsType<TimeoutException>(earlyRediscovery);
        Assert.Equal(1, markerReadsBeforeInterval);
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.DiscoveryCount > discoveryCount && CountMarkerReads(server, unitId: 2) == 2,
            message: "Unit 2 should be searched again once the rediscovery interval passed.");
    }

    [Fact]
    public async Task WhenTheFirstMarkerAddressIsBusy_ThenNoOtherAddressIsRead()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, new SunSpecTestChain(50000).AddModel(1)));
        server.SetBusyRange(40000, 40002);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Status == ServiceStatus.Error && server.Requests.Any(request => request.Address == 40000),
            WaitTimeout,
            message: "The busy marker read should fail the connect.");
        Assert.DoesNotContain(server.Requests, request => request.Address is 50000 or 0);
        Assert.Empty(host.Device.Units);
    }

    [Fact]
    public async Task WhenTheFirstMarkerAddressTimesOut_ThenNoOtherAddressIsRead()
    {
        // Arrange
        using var server = new SunSpecTestServer { SilenceDuration = TimeSpan.FromSeconds(1) };
        server.Start((1, new SunSpecTestChain(50000).AddModel(1)));
        server.SetSilentRange(40000, 40002);

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.RequestTimeout = TimeSpan.FromMilliseconds(300));

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => host.Device.Status == ServiceStatus.Error && server.Requests.Any(request => request.Address == 40000),
            WaitTimeout,
            message: "The marker read should time out and fail the connect.");
        Assert.DoesNotContain(server.Requests, request => request.Address is 50000 or 0);
        Assert.Empty(host.Device.Units);
    }

    [Fact]
    public async Task WhenAMissingUnitGetsItsChain_ThenItIsDiscoveredWithoutAConfigurationChange()
    {
        // Arrange
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.UnitIds = [1, 2];
            device.MinimumRediscoveryInterval = TimeSpan.FromMilliseconds(500);
        });
        var device = host.Device;
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.StatusMessage == "Unit 2 not found: no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected)",
            WaitTimeout,
            message: "Unit 1 should be discovered without unit 2.");

        // Act
        server.WriteChain(CreateChain(), unitId: 2);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.Units.GetValueOrDefault(2)?.Devices[0].Common?.Mn == "Vendor",
            WaitTimeout,
            message: "Unit 2 should be discovered and read once it has a chain.");
        Assert.Equal([1, 2], device.Units.Keys.Order());
    }

    [Fact]
    public async Task WhenAFoundUnitLosesItsMarker_ThenLaterDiscoveriesReadNoOtherAddress()
    {
        // Arrange
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.UnitIds = [1, 2];
            device.MinimumRediscoveryInterval = TimeSpan.FromMilliseconds(200);
        });
        var device = host.Device;
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.StatusMessage == "Unit 2 not found: no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected)",
            WaitTimeout,
            message: "Unit 1 should be discovered without unit 2.");
        var discoveryCount = device.DiscoveryCount;
        var requestCount = server.Requests.Count;

        // Act
        server.WriteRegisters(40000, [0, 0]);
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.DiscoveryCount >= discoveryCount + 3,
            WaitTimeout,
            message: "Several rediscoveries should run.");

        // Assert
        var unitOneRequests = server.Requests.Skip(requestCount).Where(request => request.UnitId == 1).ToArray();
        Assert.Contains(unitOneRequests, request => request.Address == 40000);
        Assert.DoesNotContain(unitOneRequests, request => request.Address is 50000 or 0);
    }

    [Fact]
    public async Task WhenAPlannedRediscoveryRuns_ThenTheStatusStaysRunningAndTheMissingUnitIsWarnedOnce()
    {
        // Arrange
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateChain()));
        var logger = new RecordingLogger<SunSpecDevice>();
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device =>
        {
            device.UnitIds = [1, 2];
            device.MinimumRediscoveryInterval = TimeSpan.FromMilliseconds(200);
        }, logger);
        var device = host.Device;
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.StatusMessage == "Unit 2 not found: no \"SunS\" marker at 40000, 50000 or 0 (all reads rejected)",
            WaitTimeout,
            message: "Unit 1 should be discovered without unit 2.");

        var discoveryCount = device.DiscoveryCount;
        var statusChanges = new ConcurrentQueue<string>();
        using var subscription = host.Context.GetPropertyChangeObservable(ImmediateScheduler.Instance)
            .Where(change => ReferenceEquals(change.Property.Subject, device) &&
                             change.Property.Name is nameof(SunSpecDevice.IsConnected) or nameof(SunSpecDevice.Status) or nameof(SunSpecDevice.StatusMessage))
            .Subscribe(change => statusChanges.Enqueue($"{change.Property.Name}: {change.GetNewValue<object?>()}"));

        // Act
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.DiscoveryCount >= discoveryCount + 2,
            WaitTimeout,
            message: "Two planned rediscoveries should run.");

        // Assert
        Assert.Empty(statusChanges);
        Assert.Single(logger.Warnings, warning => warning.Contains("unit 2 has no \"SunS\" marker", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ModbusExceptionCode.GatewayPathUnavailable)]
    [InlineData(ModbusExceptionCode.GatewayTargetDeviceFailedToRespond)]
    public async Task WhenAGatewayCannotReachAUnit_ThenOnlyTheOtherUnitsAreDiscovered(ModbusExceptionCode exceptionCode)
    {
        // Arrange
        using var server = new SunSpecTestServer(1, 2);
        server.SetUnitException(2, exceptionCode);
        server.Start((1, CreateChain()));
        var logger = new RecordingLogger<SunSpecDevice>();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.UnitIds = [1, 2], logger);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.Units.GetValueOrDefault(1)?.Devices[0].Common?.Mn == "Vendor",
            WaitTimeout,
            message: "Unit 1 should be discovered and read.");
        Assert.Equal([1], device.Units.Keys);
        Assert.Contains(logger.Warnings, warning => warning.Contains("unit 2 cannot be reached through the gateway", StringComparison.Ordinal));
        Assert.Equal("Unit 2 not found", device.StatusMessage);
    }

    [Fact]
    public async Task WhenAUnitHasAMalformedChain_ThenItIsSkippedWithAnError()
    {
        // Arrange: the second model claims more registers than the device serves.
        using var server = new SunSpecTestServer(1, 2);
        server.Start((1, CreateChain()), (2, new SunSpecTestChain().AddModel(1).AddRawModel([64998, 50])));
        var logger = new RecordingLogger<SunSpecDevice>();

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.UnitIds = [1, 2], logger);
        var device = host.Device;

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.Units.GetValueOrDefault(1)?.Devices[0].Common?.Mn == "Vendor",
            WaitTimeout,
            message: "Unit 1 should be discovered and read.");
        Assert.Equal([1], device.Units.Keys);
        Assert.Contains(logger.Errors, error => error.Contains("unit 2 has a malformed model chain", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenAModelIsTooShortForAScaleFactor_ThenThePointsItScalesAreSkippedAndTheRestIsRead()
    {
        // Arrange: model 121 is 30 registers long; at 29 its last point, ECPNomHz_SF, is missing.
        var chain = new SunSpecTestChain()
            .AddModel(1, new Dictionary<string, object?> { ["Mn"] = "Vendor" })
            .AddModel(121, new Dictionary<string, object?> { ["WMax"] = 5000, ["WMax_SF"] = 0, ["ECPNomHz"] = 50 }, length: 29)
            .AddModel(103, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0 });
        using var server = new SunSpecTestServer();
        server.Start((1, chain));

        // Act
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port);
        var device = host.Device;

        // Assert
        ISunSpecModel[] GetModels() => device.Units.GetValueOrDefault(1)?.Devices[0].Models ?? [];
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected &&
                  GetModels().OfType<SunSpecBasicSettings>().FirstOrDefault()?.WMax == 5000m &&
                  GetModels().OfType<SunSpecInverter>().FirstOrDefault()?.W == 1500m,
            WaitTimeout,
            message: "The shortened model and the model after it should be read.");
        var settings = GetModels().OfType<SunSpecBasicSettings>().Single();
        Assert.Null(settings.ECPNomHz);
        Assert.Null(settings.ECPNomHz_SF);
        Assert.Equal(ServiceStatus.Running, device.Status);
    }

    [Fact]
    public async Task WhenTheModelDefinitionsPathIsInvalid_ThenStatusIsErrorUntilTheConfigurationIsFixed()
    {
        // Arrange
        using var server = new SunSpecTestServer();
        server.Start((1, CreateChain()));
        await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.ModelDefinitionsPath = "invalid\0path");
        var device = host.Device;
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.Status == ServiceStatus.Error && device.StatusMessage is not null,
            WaitTimeout,
            message: "An invalid definitions path should be reported as an error.");

        // Act
        device.ModelDefinitionsPath = null;
        await device.ApplyConfigurationAsync(CancellationToken.None);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(
            () => device.IsConnected && device.Units.GetValueOrDefault(1)?.Devices[0].Common?.Mn == "Vendor",
            WaitTimeout,
            message: "The device should connect once the path is fixed.");
        Assert.Equal(ServiceStatus.Running, device.Status);
    }

    [Fact]
    public async Task WhenTheSourceRestartsWithUnchangedDefinitions_ThenDynamicModelsAreKept()
    {
        // Arrange
        var directory = Path.Combine(Path.GetTempPath(), $"sunspec-models-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "model_64999.json"), SunSpecDynamicModelTests.DefinitionJson);
            var chain = new SunSpecTestChain()
                .AddModel(1)
                .AddModel(64999, new Dictionary<string, object?> { ["W"] = 1500, ["W_SF"] = 0, ["N"] = 0 }, definition: SunSpecDynamicModelTests.ParseDefinition());
            using var server = new SunSpecTestServer();
            server.Start((1, chain));
            await using var host = await HostedSunSpecDevice.StartAsync(server.Port, device => device.ModelDefinitionsPath = directory);
            var device = host.Device;

            SunSpecDynamicModel? GetDynamicModel() => device.Units.GetValueOrDefault(1)?.Devices[0].Models.OfType<SunSpecDynamicModel>().FirstOrDefault();
            await AsyncTestHelpers.WaitUntilAsync(
                () => GetDynamicModel()?.TryGetRegisteredSubject()?.TryGetProperty("W")?.GetValue() is 1500m,
                WaitTimeout,
                message: "The dynamic model should be read.");
            var model = GetDynamicModel();
            var discoveryCount = device.DiscoveryCount;

            // Act
            await device.ApplyConfigurationAsync(CancellationToken.None);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(
                () => device.DiscoveryCount > discoveryCount && device.IsConnected,
                WaitTimeout,
                message: "The source should restart and discover again.");
            Assert.Same(model, GetDynamicModel());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
