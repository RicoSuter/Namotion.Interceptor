using HomeBlaze.Abstractions.Discovery;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;
using Namotion.Devices.Shelly.Discovery;

namespace Namotion.Devices.Shelly.Tests.Discovery;

public class ShellyBluButtonDiscoveryTests
{
    private const string ButtonAddress = "7C:C6:B6:12:34:56";
    private const string EncryptedAddress = "7C:C6:B6:12:34:57";
    private const string SensorAddress = "7C:C6:B6:12:34:58";

    private readonly FakeTimeProvider _time = new();
    private readonly IInterceptorSubjectContext _context = InterceptorSubjectContext.Create().WithRegistry();

    private ShellyDevice CreateGateway(string name)
    {
        var gateway = new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance) { Name = name, TimeProvider = _time };
        ((IInterceptorSubject)gateway).Context.AddFallbackContext(_context);
        return gateway;
    }

    private static void Hear(ShellyDevice gateway, string macAddress, byte[] serviceData, int signalStrength = -60, string? name = "SBBT-002C") =>
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(macAddress, serviceData, signalStrength, name));

    [Fact]
    public void WhenGatewaysHeardDevices_ThenOnlyButtonsAndEncryptedDevicesAreFound()
    {
        // Arrange
        var gateway = CreateGateway("Garage");
        Hear(gateway, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01));
        Hear(gateway, EncryptedAddress, Convert.FromHexString("4511223344556677889900AABB"), name: null);
        Hear(gateway, SensorAddress, BTHomeTestPackets.Plain(1, 0x01, 0x64, 0x02, 0xCA, 0x09), name: "SBHT-003C");

        // Act
        var devices = ShellyBluButtonDiscovery.GetDevices([gateway]);

        // Assert
        Assert.Equal(new[] { ButtonAddress, EncryptedAddress }, devices.Select(device => device.Key));
        Assert.False(devices[0].IsEncrypted);
        Assert.True(devices[1].IsEncrypted);
        Assert.Null(devices[1].ModelName);
    }

    [Fact]
    public void WhenTwoGatewaysHeardTheSameButton_ThenItIsFoundOnceWithTheStrongestSignalAndItsGateway()
    {
        // Arrange
        var garage = CreateGateway("Garage");
        var kitchen = CreateGateway("Kitchen");
        Hear(garage, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01), signalStrength: -80);
        Hear(kitchen, ButtonAddress, BTHomeTestPackets.Plain(1, 0x01, 0x64), signalStrength: -55, name: null);

        // Act
        var devices = ShellyBluButtonDiscovery.GetDevices([garage, kitchen]);

        // Assert
        var device = Assert.Single(devices);
        Assert.Equal(-55, device.SignalStrength);
        Assert.Equal("Kitchen", device.GatewayTitle);
        Assert.Equal("SBBT-002C", device.ModelName);
    }

    [Fact]
    public void WhenAWeakerGatewayHeardTheButtonLater_ThenItIsFoundWithTheLatestTimeHeard()
    {
        // Arrange
        var garage = CreateGateway("Garage");
        var kitchen = CreateGateway("Kitchen");
        Hear(garage, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01), signalStrength: -55);
        _time.Advance(TimeSpan.FromSeconds(5));
        var expectedLastHeard = _time.GetUtcNow();
        Hear(kitchen, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01), signalStrength: -80);
        _time.Advance(TimeSpan.FromSeconds(3));

        // Act
        var devices = ShellyBluButtonDiscovery.GetDevices([kitchen, garage]);

        // Assert
        var device = Assert.Single(devices);
        Assert.Equal("Garage", device.GatewayTitle);
        Assert.Equal(expectedLastHeard, device.LastHeard);
    }

    [Fact]
    public void WhenAButtonWasHeardMoreThanTenMinutesAgo_ThenItIsNotFound()
    {
        // Arrange
        var gateway = CreateGateway("Garage");
        Hear(gateway, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01));

        // Act
        _time.Advance(TimeSpan.FromMinutes(10) + TimeSpan.FromSeconds(1));
        var devices = ShellyBluButtonDiscovery.GetDevices([gateway]);

        // Assert
        Assert.Empty(devices);
    }

    [Fact]
    public async Task WhenAScanRuns_ThenItYieldsTheRecentDevicesAndCompletesWithoutWaiting()
    {
        // Arrange
        var garage = CreateGateway("Garage");
        var kitchen = CreateGateway("Kitchen");
        Hear(garage, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01), signalStrength: -80);
        Hear(kitchen, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01), signalStrength: -55);
        Hear(kitchen, EncryptedAddress, Convert.FromHexString("4511223344556677889900AABB"));
        Hear(kitchen, SensorAddress, BTHomeTestPackets.Plain(1, 0x01, 0x64, 0x02, 0xCA, 0x09), name: "SBHT-003C");
        ISubjectDiscovery discovery = new ShellyBluButtonDiscovery(_context);

        // Act
        var scan = CollectAsync(discovery);

        // Assert
        Assert.True(scan.IsCompletedSuccessfully);
        var results = await scan;
        Assert.Equal(new[] { ButtonAddress, EncryptedAddress }, results.Select(result => result.Key));
        Assert.Equal("Kitchen", ((ShellyDiscoveredBluDevice)results[0]).GatewayTitle);
    }

    [Fact]
    public async Task WhenTheRegistryHasNoShellyDevice_ThenTheScanCompletesWithNothing()
    {
        // Arrange
        ISubjectDiscovery discovery = new ShellyBluButtonDiscovery(_context);

        // Act
        var scan = CollectAsync(discovery);

        // Assert
        Assert.True(scan.IsCompletedSuccessfully);
        Assert.Empty(await scan);
    }

    [Fact]
    public async Task WhenTheContextHasNoRegistry_ThenTheScanCompletesWithNothing()
    {
        // Arrange
        ISubjectDiscovery discovery = new ShellyBluButtonDiscovery(InterceptorSubjectContext.Create());

        // Act
        var scan = CollectAsync(discovery);

        // Assert
        Assert.True(scan.IsCompletedSuccessfully);
        Assert.Empty(await scan);
    }

    private static async Task<List<IDiscoveryResult>> CollectAsync(ISubjectDiscovery discovery)
    {
        var results = new List<IDiscoveryResult>();
        await foreach (var result in discovery.DiscoverAsync(CancellationToken.None))
            results.Add(result);

        return results;
    }

    [Theory]
    [InlineData("7C:C6:B6:12:34:56", true)]
    [InlineData("7c-c6-b6-12-34-56", true)]
    [InlineData("7cc6b6123456", true)]
    [InlineData("7C:C6:B6:12:34:57", false)]
    [InlineData(null, false)]
    public void WhenAButtonIsCompared_ThenItsNormalizedMacAddressDecides(string? macAddress, bool expectedMatch)
    {
        // Arrange
        var found = new ShellyDiscoveredBluDevice(ButtonAddress, "SBBT-002C", -60, "Garage", IsEncrypted: false, DateTimeOffset.UnixEpoch);
        var button = new ShellyBluButton(_time, NullLogger<ShellyBluButton>.Instance) { MacAddress = macAddress };

        // Act
        var isMatch = found.Matches(button);

        // Assert
        Assert.Equal(expectedMatch, isMatch);
    }

    [Theory]
    [InlineData("SBBT-002C", false, "SBBT-002C 7C:C6:B6:12:34:56", "-60 dBm at Garage")]
    [InlineData(null, true, "7C:C6:B6:12:34:56", "-60 dBm at Garage, encrypted")]
    public void WhenADeviceIsFound_ThenItIsShownWithModelAddressSignalAndGateway(string? modelName, bool isEncrypted, string expectedDisplayName, string expectedDetail)
    {
        // Arrange & Act
        var found = new ShellyDiscoveredBluDevice(ButtonAddress, modelName, -60, "Garage", isEncrypted, DateTimeOffset.UnixEpoch);

        // Assert
        Assert.Equal(ButtonAddress, found.Key);
        Assert.Equal(expectedDisplayName, found.DisplayName);
        Assert.Equal(expectedDetail, found.Detail);
    }
}
