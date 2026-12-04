using HomeBlaze.Abstractions.Discovery;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;

namespace Namotion.Devices.Shelly.Tests;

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
        gateway.ReceiveBluetoothEvent(ShellyBluetoothEvents.DataElement(macAddress, serviceData, signalStrength, name));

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
    public async Task WhenAButtonIsHeardDuringTheScan_ThenItIsFoundAfterTheNextRead()
    {
        // Arrange
        var gateway = CreateGateway("Garage");
        Hear(gateway, ButtonAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01));
        ISubjectDiscovery discovery = new ShellyBluButtonDiscovery(_context, _time);
        using var cancellation = new CancellationTokenSource();
        await using var enumerator = discovery.DiscoverAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);
        Assert.True(await enumerator.MoveNextAsync());
        var first = enumerator.Current;

        // Act
        var next = enumerator.MoveNextAsync();
        Hear(gateway, ButtonAddress, BTHomeTestPackets.Plain(2, 0x3A, 0x01));
        Hear(gateway, EncryptedAddress, Convert.FromHexString("4511223344556677889900AABB"));
        _time.Advance(ShellyBluButtonDiscovery.ReadInterval);

        // Assert
        Assert.True(await next);
        Assert.Equal(ButtonAddress, first.Key);
        Assert.Equal(EncryptedAddress, enumerator.Current.Key);
    }

    [Fact]
    public async Task WhenTheContextHasNoRegistry_ThenNothingIsFound()
    {
        // Arrange
        ISubjectDiscovery discovery = new ShellyBluButtonDiscovery(InterceptorSubjectContext.Create(), _time);

        // Act
        var results = new List<IDiscoveryResult>();
        await foreach (var result in discovery.DiscoverAsync(CancellationToken.None))
            results.Add(result);

        // Assert
        Assert.Empty(results);
    }

    [Fact]
    public async Task WhenTheScanIsCanceled_ThenTheEnumerationEnds()
    {
        // Arrange
        CreateGateway("Garage");
        ISubjectDiscovery discovery = new ShellyBluButtonDiscovery(_context, _time);
        using var cancellation = new CancellationTokenSource();
        await using var enumerator = discovery.DiscoverAsync(cancellation.Token).GetAsyncEnumerator(cancellation.Token);
        var next = enumerator.MoveNextAsync();

        // Act
        await cancellation.CancelAsync();

        // Assert
        Assert.False(await next);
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
        var found = new ShellyDiscoveredBluDevice(ButtonAddress, "SBBT-002C", -60, "Garage", IsEncrypted: false);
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
        var found = new ShellyDiscoveredBluDevice(ButtonAddress, modelName, -60, "Garage", isEncrypted);

        // Assert
        Assert.Equal(ButtonAddress, found.Key);
        Assert.Equal(expectedDisplayName, found.DisplayName);
        Assert.Equal(expectedDetail, found.Detail);
    }
}
