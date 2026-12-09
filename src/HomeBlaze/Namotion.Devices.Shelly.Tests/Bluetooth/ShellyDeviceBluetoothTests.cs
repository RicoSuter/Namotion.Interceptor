using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;
using Namotion.Devices.Shelly.Bluetooth;
using Namotion.Devices.Shelly.Status;

namespace Namotion.Devices.Shelly.Tests.Bluetooth;

public class ShellyDeviceBluetoothTests
{
    private const string MacAddress = "7C:C6:B6:12:34:56";

    private readonly FakeTimeProvider _time = new();
    private readonly RecordingLogger<ShellyDevice> _logger = new();

    private ShellyDevice CreateGateway() =>
        new(new TestHttpClientFactory(), _logger) { Name = "Garage", HostAddress = "192.0.2.10", TimeProvider = _time };

    private void Send(ShellyDevice gateway, byte[] message) =>
        new ShellyWebSocketClient(gateway, _logger).HandleMessage(message);

    [Fact]
    public void WhenAScriptSendsABluetoothEvent_ThenTheAdvertisementIsPublished()
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        using var subscription = gateway.Subscribe(advertisements.Add);
        byte[] serviceData = BTHomeTestPackets.Plain(1, 0x3A, 0x01);

        // Act
        Send(gateway, ShellyBluetoothEvents.Notification(ShellyBluetoothEvents.Data(MacAddress, serviceData), component: "script:3"));

        // Assert
        var advertisement = Assert.Single(advertisements);
        Assert.Equal(MacAddress, advertisement.MacAddress);
        Assert.Equal(-67, advertisement.SignalStrength);
        Assert.Equal("SBBT-002C", advertisement.Name);
        Assert.Equal(serviceData, advertisement.ServiceData.ToArray());
        Assert.Same(gateway, advertisement.GatewayDevice);
        Assert.Equal(_time.GetUtcNow(), advertisement.ReceivedAt);
    }

    [Theory]
    [InlineData("input:0", ShellyBluetoothRelay.EventName)]
    [InlineData("script:1", "single_push")]
    [InlineData("ble", ShellyBluetoothRelay.EventName)]
    public void WhenEventIsNotTheRelayEventOfAScript_ThenItIsIgnored(string component, string eventName)
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        using var subscription = gateway.Subscribe(advertisements.Add);

        // Act
        Send(gateway, ShellyBluetoothEvents.Notification(
            ShellyBluetoothEvents.Data(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)), component, eventName));

        // Assert
        Assert.Empty(advertisements);
        Assert.Empty(gateway.BluetoothRelay.GetRecentDevices());
    }

    [Theory]
    [InlineData("""{ "rssi": -67, "data": "RAABOgE=" }""")]
    [InlineData("""{ "addr": "7c:c6:b6:12:34:56", "rssi": -67 }""")]
    [InlineData("""{ "addr": "7c:c6:b6:12:34:56", "rssi": -67, "data": "not base64!" }""")]
    [InlineData("""{ "addr": "7c:c6:b6:12:34", "rssi": -67, "data": "RAABOgE=" }""")]
    [InlineData("""{ "addr": "7c:c6:b6:12:34:56", "data": "RAABOgE=" }""")]
    [InlineData("""{ "addr": 7, "rssi": -67, "data": "RAABOgE=" }""")]
    [InlineData("""[ "7c:c6:b6:12:34:56" ]""")]
    public void WhenEventDataIsMalformed_ThenItIsDroppedAndLoggedAtDebug(string data)
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        using var subscription = gateway.Subscribe(advertisements.Add);

        // Act
        Send(gateway, ShellyBluetoothEvents.Notification(JsonNode.Parse(data)!));

        // Assert
        Assert.Empty(advertisements);
        Assert.Empty(gateway.BluetoothRelay.GetRecentDevices());
        Assert.Contains(_logger.Entries, entry => entry.Level == LogLevel.Debug);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void WhenASubscriberThrows_ThenOthersStillReceiveAndOnlyTheFirstFailureIsAWarning()
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        using var throwingSubscription = gateway.Subscribe(_ => throw new InvalidOperationException("Subscriber failed"));
        using var subscription = gateway.Subscribe(advertisements.Add);

        // Act
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)));
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(2, 0x3A, 0x01)));

        // Assert
        Assert.Equal(2, advertisements.Count);
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public void WhenSubscriptionIsDisposed_ThenNoMoreAdvertisementsArrive()
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        var subscription = gateway.Subscribe(advertisements.Add);
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Act
        subscription.Dispose();
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(2, 0x3A, 0x01)));

        // Assert
        Assert.Single(advertisements);
    }

    [Theory]
    [InlineData("4400013A01", false, true)]
    [InlineData("440001016402CA09", false, false)]
    [InlineData("4511223344556677889900AABB", true, false)]
    [InlineData("203A01", false, false)]
    public void WhenADeviceIsHeard_ThenItsEncryptedAndButtonFlagsAreRecorded(string serviceDataHex, bool isEncrypted, bool hasButton)
    {
        // Arrange
        var gateway = CreateGateway();

        // Act
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, Convert.FromHexString(serviceDataHex)));

        // Assert
        var device = Assert.Single(gateway.BluetoothRelay.GetRecentDevices());
        Assert.Equal(MacAddress, device.MacAddress);
        Assert.Equal("SBBT-002C", device.Name);
        Assert.Equal(-67, device.SignalStrength);
        Assert.Equal(isEncrypted, device.IsEncrypted);
        Assert.Equal(hasButton, device.HasButton);
        Assert.Equal(_time.GetUtcNow(), device.LastHeard);
    }

    [Fact]
    public void WhenALaterBroadcastHasNoButtonOrName_ThenTheButtonFlagAndTheNameAreKept()
    {
        // Arrange
        var gateway = CreateGateway();
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Act
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(2, 0x01, 0x64), signalStrength: -80, name: null));

        // Assert
        var device = Assert.Single(gateway.BluetoothRelay.GetRecentDevices());
        Assert.True(device.HasButton);
        Assert.Equal("SBBT-002C", device.Name);
        Assert.Equal(-80, device.SignalStrength);
    }

    [Fact]
    public void WhenADeviceWasHeardMoreThanTenMinutesAgo_ThenItIsNotListed()
    {
        // Arrange
        var gateway = CreateGateway();
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Act
        _time.Advance(TimeSpan.FromMinutes(10));
        var devicesAfterTenMinutes = gateway.BluetoothRelay.GetRecentDevices();
        _time.Advance(TimeSpan.FromSeconds(1));
        var devicesAfterThat = gateway.BluetoothRelay.GetRecentDevices();

        // Assert
        Assert.Single(devicesAfterTenMinutes);
        Assert.Empty(devicesAfterThat);
    }

    [Fact]
    public void WhenMoreThan32DevicesAreHeard_ThenTheOldestIsEvicted()
    {
        // Arrange
        var gateway = CreateGateway();

        // Act
        for (var index = 0; index < 33; index++)
        {
            gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement($"7C:C6:B6:12:34:{index:X2}", BTHomeTestPackets.Plain(1, 0x3A, 0x01)));
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        // Assert
        var devices = gateway.BluetoothRelay.GetRecentDevices();
        Assert.Equal(32, devices.Count);
        Assert.DoesNotContain(devices, device => device.MacAddress == "7C:C6:B6:12:34:00");
        Assert.Contains(devices, device => device.MacAddress == "7C:C6:B6:12:34:20");
    }

    [Fact]
    public void WhenAdvertisementIsCreatedWithAnInvalidAddress_ThenItThrows()
    {
        // Arrange
        var gateway = CreateGateway();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => new ShellyBluetoothAdvertisement("7C:C6", -60, null, Array.Empty<byte>(), gateway, _time.GetUtcNow()));
    }

    [Fact]
    public void WhenADeliveryFailsAgainAfterASuccessfulOne_ThenTheNewFailureIsAWarningAgain()
    {
        // Arrange
        var gateway = CreateGateway();
        var isFailing = true;
        using var subscription = gateway.Subscribe(_ =>
        {
            if (isFailing)
                throw new InvalidOperationException("Subscriber failed");
        });

        // Act
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)));
        isFailing = false;
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(2, 0x3A, 0x01)));
        isFailing = true;
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(MacAddress, BTHomeTestPackets.Plain(3, 0x3A, 0x01)));

        // Assert
        Assert.Equal(2, _logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level == LogLevel.Debug);
    }

    [Theory]
    [InlineData("""{ "method": "NotifyEvent", "params": [ 1 ] }""")]
    [InlineData("""{ "method": "NotifyEvent", "params": { "events": { "component": "script:1" } } }""")]
    [InlineData("""{ "method": "NotifyEvent", "params": { "events": [ 1, "script:1", null, [ ] ] } }""")]
    [InlineData("""{ "method": "NotifyEvent", "params": { "events": [ { "component": 1, "event": "homeblaze_bthome", "data": { } } ] } }""")]
    [InlineData("""{ "method": "NotifyEvent", "params": { "events": [ { "component": "script:1", "event": 1, "data": { } } ] } }""")]
    [InlineData("""{ "method": 7, "params": { "events": [ ] } }""")]
    public void WhenTheEventEnvelopeIsMalformed_ThenNothingIsDeliveredOrLoggedAsAWarning(string message)
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        using var subscription = gateway.Subscribe(advertisements.Add);

        // Act
        var response = new ShellyWebSocketClient(gateway, _logger).HandleMessage(Encoding.UTF8.GetBytes(message));

        // Assert
        Assert.Null(response);
        Assert.Empty(advertisements);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }

    [Fact]
    public void WhenANotificationMixesRelayAndOtherEvents_ThenOnlyTheRelayEventsAreDelivered()
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        using var subscription = gateway.Subscribe(advertisements.Add);

        // Act
        Send(gateway, ShellyBluetoothEvents.NotificationWithEvents(
            ShellyBluetoothEvents.Event(ShellyBluetoothEvents.Data("7C:C6:B6:12:34:01", BTHomeTestPackets.Plain(1, 0x3A, 0x01)), component: "script:3"),
            ShellyBluetoothEvents.Event(new JsonObject { ["state"] = true }, component: "input:0", eventName: "single_push"),
            ShellyBluetoothEvents.Event(ShellyBluetoothEvents.Data("7C:C6:B6:12:34:02", BTHomeTestPackets.Plain(1, 0x3A, 0x01)), component: "ble"),
            ShellyBluetoothEvents.Event(ShellyBluetoothEvents.Data("7C:C6:B6:12:34:03", BTHomeTestPackets.Plain(1, 0x3A, 0x01)), component: "script:1", eventName: "other"),
            ShellyBluetoothEvents.Event(ShellyBluetoothEvents.Data("7C:C6:B6:12:34:04", BTHomeTestPackets.Plain(1, 0x3A, 0x01)), component: "script:5")));

        // Assert
        Assert.Equal(["7C:C6:B6:12:34:01", "7C:C6:B6:12:34:04"], advertisements.Select(advertisement => advertisement.MacAddress));
    }

    [Theory]
    [InlineData("""\u0073cript:3""", true)]
    [InlineData("""script\u003A3""", true)]
    [InlineData("""\u0073crip""", false)]
    [InlineData("""scrip\u0074""", false)]
    public void WhenTheComponentIsJsonEscaped_ThenItIsReadAsItsUnescapedValue(string escapedComponent, bool isDelivered)
    {
        // Arrange
        var gateway = CreateGateway();
        var advertisements = new List<ShellyBluetoothAdvertisement>();
        using var subscription = gateway.Subscribe(advertisements.Add);
        var data = ShellyBluetoothEvents.Data(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)).ToJsonString();
        var message = $$"""{ "method": "NotifyEvent", "params": { "events": [ { "component": "{{escapedComponent}}", "event": "homeblaze_bthome", "data": {{data}} } ] } }""";

        // Act
        Send(gateway, Encoding.UTF8.GetBytes(message));

        // Assert
        Assert.Equal(isDelivered ? 1 : 0, advertisements.Count);
    }
}
