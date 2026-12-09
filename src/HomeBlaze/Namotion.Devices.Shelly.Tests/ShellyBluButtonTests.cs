using System.Collections.Concurrent;
using HomeBlaze.Abstractions.Inputs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor.Testing;
using Xunit;
using Namotion.Devices.Shelly.Bluetooth;

namespace Namotion.Devices.Shelly.Tests;

public class ShellyBluButtonTests
{
    private const string MacAddress = "7C:C6:B6:12:34:56";
    private const string EncryptionKey = "231d39c1d7cc1ab1aee224cd096db932";

    private static readonly byte[] Key = Convert.FromHexString(EncryptionKey);
    private static readonly byte[] MacAddressBytes = Convert.FromHexString("7CC6B6123456");

    private readonly FakeTimeProvider _time = new();
    private readonly ShellyDevice _garage = CreateGateway("Garage");
    private readonly ShellyDevice _kitchen = CreateGateway("Kitchen");

    private static ShellyDevice CreateGateway(string name) =>
        new(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance) { Name = name };

    private ShellyBluButton CreateButton(string? macAddress = MacAddress, string? encryptionKey = null) =>
        new(_time, NullLogger<ShellyBluButton>.Instance) { MacAddress = macAddress, EncryptionKey = encryptionKey };

    private ShellyBluetoothAdvertisement Advertisement(
        byte[] serviceData, ShellyDevice? gateway = null, string macAddress = MacAddress, int signalStrength = -60, DateTimeOffset? receivedAt = null) =>
        new(macAddress, signalStrength, "SBBT-002C", serviceData, gateway ?? _garage, receivedAt ?? _time.GetUtcNow());

    private static byte[] Encrypted(uint counter, params byte[] objects) =>
        BTHomeTestPackets.Encrypt(Key, MacAddressBytes, BTHomeTestPackets.Encrypted, counter, objects);

    private static List<ButtonEvent> Record(ShellyBluButton button)
    {
        var events = new List<ButtonEvent>();
        button.Subscribe(events.Add);
        return events;
    }

    [Theory]
    [InlineData(0x01, ButtonState.Release, 1)]
    [InlineData(0x02, ButtonState.Release, 2)]
    [InlineData(0x03, ButtonState.Release, 3)]
    [InlineData(0x04, ButtonState.LongRelease, 1)]
    [InlineData(0x05, ButtonState.LongRelease, 2)]
    [InlineData(0x06, ButtonState.LongRelease, 3)]
    public void WhenAButtonEventArrives_ThenItIsPublishedWithItsStateAndPressCount(int buttonEvent, ButtonState expectedState, int expectedPressCount)
    {
        // Arrange
        var button = CreateButton();
        var events = new List<ButtonEvent>();
        var pressCountsDuringEvents = new List<int?>();
        button.Subscribe(published =>
        {
            events.Add(published);
            pressCountsDuringEvents.Add(button.PressCount);
        });

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, (byte)buttonEvent)));

        // Assert
        var buttonEventPublished = Assert.Single(events);
        Assert.Equal(expectedState, buttonEventPublished.ButtonState);
        Assert.Equal(expectedPressCount, buttonEventPublished.PressCount);
        Assert.Same(button, buttonEventPublished.Button);
        Assert.Equal(MacAddress, buttonEventPublished.DeviceId);
        Assert.Equal(_time.GetUtcNow(), buttonEventPublished.Timestamp);
        Assert.Equal(new int?[] { expectedPressCount }, pressCountsDuringEvents);
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Theory]
    [InlineData(0x00)]
    [InlineData(0x07)]
    [InlineData(0x82)]
    public void WhenButtonEventIsNoneOrUnknown_ThenNoEventIsPublished(int buttonEvent)
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x01, 0x50, 0x3A, (byte)buttonEvent)));

        // Assert
        Assert.Empty(events);
        Assert.Equal(0.8m, button.BatteryLevel);
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0xFE)]
    public void WhenHoldPressAndHoldReleaseArrive_ThenDownThenLongReleaseWithPressCountOneArePublished(int holdPress)
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, (byte)holdPress)));
        var stateWhileHeld = button.ButtonState;
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x81)));

        // Assert
        Assert.Equal(ButtonState.Down, stateWhileHeld);
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease }, events.Select(item => item.ButtonState));
        Assert.Equal(1, events[1].PressCount);
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0xFE)]
    public void WhenHoldReleaseIsLost_ThenTheHoldEndsAfter60Seconds(int holdPress)
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, (byte)holdPress)));

        // Act
        _time.Advance(TimeSpan.FromSeconds(59));
        var countBeforeTimeout = events.Count;
        _time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal(1, countBeforeTimeout);
        Assert.Equal(ButtonState.LongRelease, events[^1].ButtonState);
        Assert.Equal(1, events[^1].PressCount);
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0xFE)]
    public void WhenHoldReleaseArrivesBeforeTheTimeout_ThenTheTimerPublishesNothing(int holdPress)
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, (byte)holdPress)));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x81)));

        // Act
        _time.Advance(TimeSpan.FromSeconds(61));

        // Assert
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease }, events.Select(item => item.ButtonState));
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0xFE)]
    public void WhenAPressArrivesWhileAHoldIsOpen_ThenTheHoldEndsFirst(int holdPress)
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, (byte)holdPress)));

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x02)));

        // Assert
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease, ButtonState.Release }, events.Select(item => item.ButtonState));
        Assert.Equal(new[] { 1, 1, 2 }, events.Select(item => item.PressCount));
    }

    [Fact]
    public void WhenHoldReleaseArrivesWithoutAHoldPress_ThenALongReleaseIsPublished()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x81)));

        // Assert
        var published = Assert.Single(events);
        Assert.Equal(ButtonState.LongRelease, published.ButtonState);
        Assert.Equal(1, published.PressCount);
    }

    [Fact]
    public void WhenAPacketIsAccepted_ThenBatterySignalGatewayAndLastUpdatedAreSet()
    {
        // Arrange
        var button = CreateButton();

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x01, 0x5A, 0x3A, 0x01), _kitchen, signalStrength: -71));

        // Assert
        Assert.Equal(0.9m, button.BatteryLevel);
        Assert.Equal(-71, button.SignalStrength);
        Assert.Equal("Kitchen", button.LastGateway);
        Assert.Equal(_time.GetUtcNow(), button.LastUpdated);
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenTheSameUnencryptedPacketArrivesFromTwoGateways_ThenItIsPublishedOnce()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        var serviceData = BTHomeTestPackets.Plain(5, 0x3A, 0x01);

        // Act
        button.ReceiveAdvertisement(Advertisement(serviceData, _garage));
        button.ReceiveAdvertisement(Advertisement(serviceData, _kitchen));

        // Assert
        Assert.Single(events);
        Assert.Equal("Garage", button.LastGateway);
    }

    [Fact]
    public void WhenPacketIdCopiesArriveOutOfOrder_ThenEachPacketIsPublishedOnce()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(5, 0x3A, 0x01), _garage));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(6, 0x3A, 0x02), _garage));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(5, 0x3A, 0x01), _kitchen));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(6, 0x3A, 0x02), _kitchen));

        // Assert
        Assert.Equal(new[] { 1, 2 }, events.Select(item => item.PressCount));
    }

    [Fact]
    public void WhenTheSamePacketIdArrives60SecondsLater_ThenItIsPublishedAgain()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(5, 0x3A, 0x01)));

        // Act
        _time.Advance(TimeSpan.FromSeconds(59));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(5, 0x3A, 0x01)));
        var countWithinWindow = events.Count;
        _time.Advance(TimeSpan.FromSeconds(1));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(5, 0x3A, 0x01)));

        // Assert
        Assert.Equal(1, countWithinWindow);
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void WhenAnUnencryptedPacketHasNoPacketId_ThenItIsAccepted()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        byte[] serviceData = [BTHomeTestPackets.Unencrypted, 0x3A, 0x01];

        // Act
        button.ReceiveAdvertisement(Advertisement(serviceData));
        button.ReceiveAdvertisement(Advertisement(serviceData));

        // Assert
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void WhenTheSameEncryptedPacketArrivesFromTwoGateways_ThenItIsPublishedOnce()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        var serviceData = Encrypted(10, 0x00, 0x01, 0x3A, 0x01);

        // Act
        button.ReceiveAdvertisement(Advertisement(serviceData, _garage));
        button.ReceiveAdvertisement(Advertisement(serviceData, _kitchen));
        button.ReceiveAdvertisement(Advertisement(Encrypted(11, 0x00, 0x02, 0x3A, 0x02), _kitchen));

        // Assert
        Assert.Equal(new[] { 1, 2 }, events.Select(item => item.PressCount));
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public async Task WhenTheCounterIsLowerThanTheLastAccepted_ThenThePacketIsDroppedUntilTheConfigurationIsApplied()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(Encrypted(100, 0x3A, 0x01)));

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(3, 0x3A, 0x02)));
        var statusMessage = button.StatusMessage;
        var countBeforeApply = events.Count;
        await button.ApplyConfigurationAsync(CancellationToken.None);
        button.ReceiveAdvertisement(Advertisement(Encrypted(3, 0x3A, 0x02)));

        // Assert
        Assert.Equal("Counter older than the last accepted one, apply the configuration again if the button was reset", statusMessage);
        Assert.Equal(1, countBeforeApply);
        Assert.Equal(new[] { 1, 2 }, events.Select(item => item.PressCount));
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenAnEncryptedPacketArrivesWithoutAKey_ThenTheStatusAsksForTheKeyUntilAPacketIsAccepted()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(1, 0x3A, 0x01)));
        var statusMessage = button.StatusMessage;
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Assert
        Assert.Equal("Encrypted, set the encryption key", statusMessage);
        Assert.Single(events);
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenTheTagDoesNotMatch_ThenDecryptionFailsAndAGoodPacketWithTheSameCounterIsStillAccepted()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        var corrupted = Encrypted(10, 0x3A, 0x01);
        corrupted[^1] ^= 0xFF;

        // Act
        button.ReceiveAdvertisement(Advertisement(corrupted));
        var statusMessage = button.StatusMessage;
        button.ReceiveAdvertisement(Advertisement(Encrypted(10, 0x3A, 0x01)));

        // Assert
        Assert.Equal("Decryption failed, check the encryption key", statusMessage);
        Assert.Single(events);
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenAnUnencryptedPacketArrivesWhileAKeyIsSet_ThenItIsRejected()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Assert
        Assert.Empty(events);
        Assert.Equal("Unencrypted broadcast while an encryption key is set, remove the key if encryption was turned off", button.StatusMessage);
    }

    [Fact]
    public void WhenADeviceHasTwoButtons_ThenNoEventIsPublishedAndTheStatusSaysSo()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01, 0x3A, 0x00)));

        // Assert
        Assert.Empty(events);
        Assert.Equal("Devices with more than one button are not supported yet", button.StatusMessage);
    }

    [Fact]
    public void WhenAnAdvertisementIsFromAnotherMacAddress_ThenItIsIgnored()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01), macAddress: "7C:C6:B6:12:34:57"));

        // Assert
        Assert.Empty(events);
        Assert.Null(button.LastUpdated);
    }

    [Theory]
    [InlineData("7c:c6:b6:12:34:56")]
    [InlineData("7C-C6-B6-12-34-56")]
    [InlineData("7cc6b6123456")]
    public void WhenTheMacAddressHasAnotherFormat_ThenItIsNormalizedAndMatches(string macAddress)
    {
        // Arrange
        var button = CreateButton(macAddress);
        var events = Record(button);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Assert
        Assert.Equal(MacAddress, button.NormalizedMacAddress);
        Assert.Single(events);
    }

    [Theory]
    [InlineData(null, null, "No MAC address configured")]
    [InlineData("7C:C6", null, "Invalid MAC address, expected six hex bytes such as 7C:C6:B6:12:34:56")]
    [InlineData(MacAddress, "1234", "Invalid encryption key, expected 32 hex characters")]
    [InlineData(MacAddress, "231d39c1d7cc1ab1aee224cd096db93z", "Invalid encryption key, expected 32 hex characters")]
    public async Task WhenTheConfigurationIsInvalid_ThenTheButtonIsInactiveWithAStatusMessage(string? macAddress, string? encryptionKey, string expectedMessage)
    {
        // Arrange
        var button = CreateButton(macAddress, encryptionKey);
        var events = Record(button);

        // Act
        await button.ApplyConfigurationAsync(CancellationToken.None);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Assert
        Assert.Equal(expectedMessage, button.StatusMessage);
        Assert.Null(button.NormalizedMacAddress);
        Assert.Empty(events);
    }

    [Fact]
    public void WhenAnInvalidConfigurationIsCorrected_ThenTheStatusMessageIsCleared()
    {
        // Arrange
        var button = CreateButton("7C:C6");
        _ = button.NormalizedMacAddress;

        // Act
        button.MacAddress = MacAddress;
        var normalizedMacAddress = button.NormalizedMacAddress;

        // Assert
        Assert.Equal(MacAddress, normalizedMacAddress);
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenTheMacAddressChanges_ThenTheDuplicateStateIsReset()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(5, 0x3A, 0x01)));
        button.MacAddress = "7c:c6:b6:12:34:56";

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(5, 0x3A, 0x01)));

        // Assert
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public void WhenTheKeyChanges_ThenTheDuplicateStateIsReset()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(Encrypted(100, 0x3A, 0x01)));
        button.EncryptionKey = EncryptionKey.ToUpperInvariant();

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(3, 0x3A, 0x02)));

        // Assert
        Assert.Equal(new[] { 1, 2 }, events.Select(item => item.PressCount));
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public async Task WhenTwoThreadsDeliverTheSamePackets_ThenEachPacketIsPublishedOnce()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = new ConcurrentQueue<ButtonEvent>();
        button.Subscribe(events.Enqueue);
        var fromGarage = Enumerable.Range(1, 200).Select(counter => Advertisement(Encrypted((uint)counter, 0x3A, 0x01), _garage)).ToArray();
        var fromKitchen = Enumerable.Range(1, 200).Select(counter => Advertisement(Encrypted((uint)counter, 0x3A, 0x01), _kitchen)).ToArray();

        // Act
        await Task.WhenAll(
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                foreach (var advertisement in fromGarage)
                    button.ReceiveAdvertisement(advertisement);
            }),
            DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() =>
            {
                foreach (var advertisement in fromKitchen)
                    button.ReceiveAdvertisement(advertisement);
            }));

        // Assert
        Assert.Equal(200, events.Count(item => item.ButtonState == ButtonState.Release));
    }

    [Fact]
    public void WhenTheButtonIsDisposed_ThenAPendingHoldTimerPublishesNothingAndTheStreamCompletes()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<ButtonEvent>();
        var isCompleted = false;
        button.Subscribe(events.Add, () => isCompleted = true);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));

        // Act
        button.Dispose();
        _time.Advance(TimeSpan.FromSeconds(61));

        // Assert
        Assert.Single(events);
        Assert.True(isCompleted);
    }

    [Theory]
    [InlineData("Front door", MacAddress, "Front door")]
    [InlineData("", MacAddress, "BLU button 7C:C6:B6:12:34:56")]
    [InlineData("", "7cc6b6123456", "BLU button 7C:C6:B6:12:34:56")]
    [InlineData("", "7C:C6", "BLU button 7C:C6")]
    [InlineData("", null, "Shelly BLU button")]
    public void WhenTheButtonHasANameOrNot_ThenTheTitleFollows(string name, string? macAddress, string expectedTitle)
    {
        // Arrange & Act
        var button = CreateButton(macAddress);
        button.Name = name;

        // Assert
        Assert.Equal(expectedTitle, button.Title);
    }

    [Fact]
    public void WhenASlowGatewayDeliversAnAcceptedCounterLate_ThenItIsDroppedSilently()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        var press = Encrypted(10, 0x3A, 0x01);
        button.ReceiveAdvertisement(Advertisement(press, _garage));
        button.ReceiveAdvertisement(Advertisement(Encrypted(11, 0x3A, 0x02), _garage));

        // Act
        button.ReceiveAdvertisement(Advertisement(press, _kitchen));

        // Assert
        Assert.Equal(new[] { 1, 2 }, events.Select(item => item.PressCount));
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenASlowGatewayDeliversACounterThatWasNotAcceptedYet_ThenItIsPublished()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(Encrypted(11, 0x3A, 0x02), _garage));

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(10, 0x3A, 0x01), _kitchen));

        // Assert
        Assert.Equal(new[] { 2, 1 }, events.Select(item => item.PressCount));
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenACounterIs32BelowTheLastAccepted_ThenItIsAcceptedAnd33BelowIsRejected()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(Encrypted(100, 0x3A, 0x01)));

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(68, 0x3A, 0x02)));
        var statusAfterWithinWindow = button.StatusMessage;
        button.ReceiveAdvertisement(Advertisement(Encrypted(67, 0x3A, 0x03)));

        // Assert
        Assert.Null(statusAfterWithinWindow);
        Assert.Equal(new[] { 1, 2 }, events.Select(item => item.PressCount));
        Assert.Equal("Counter older than the last accepted one, apply the configuration again if the button was reset", button.StatusMessage);
    }

    [Fact]
    public void WhenTheCounterJumpsByMoreThanTheMask_ThenALowerCounterInTheWindowIsAcceptedAndACopyIsDropped()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        var jump = Encrypted(100, 0x3A, 0x02);
        button.ReceiveAdvertisement(Advertisement(Encrypted(10, 0x3A, 0x01)));
        button.ReceiveAdvertisement(Advertisement(jump));

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(80, 0x3A, 0x03)));
        button.ReceiveAdvertisement(Advertisement(jump));

        // Assert
        Assert.Equal(new[] { 1, 2, 3 }, events.Select(item => item.PressCount));
        Assert.Null(button.StatusMessage);
    }

    [Theory]
    [InlineData(0x80)]
    [InlineData(0xFE)]
    public void WhenAHoldPressArrivesAfterItsRelease_ThenNoHoldIsOpenedButItsBatteryApplies(int holdPress)
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(Encrypted(11, 0x01, 0x5A, 0x3A, 0x81), _garage));

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(10, 0x01, 0x50, 0x3A, (byte)holdPress), _kitchen, signalStrength: -75));
        _time.Advance(ShellyBluButton.HoldTimeout);

        // Assert
        Assert.Equal(new[] { ButtonState.LongRelease }, events.Select(item => item.ButtonState));
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Equal(0.8m, button.BatteryLevel);
        Assert.Equal(-75, button.SignalStrength);
        Assert.Equal("Kitchen", button.LastGateway);
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenAnAcceptedEncryptedPacketIsReplayedMuchLater_ThenItIsStillDropped()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        var press = Encrypted(10, 0x3A, 0x01);
        button.ReceiveAdvertisement(Advertisement(press));
        button.ReceiveAdvertisement(Advertisement(Encrypted(11, 0x3A, 0x02)));

        // Act
        _time.Advance(TimeSpan.FromHours(1));
        button.ReceiveAdvertisement(Advertisement(press));
        button.ReceiveAdvertisement(Advertisement(Encrypted(11, 0x3A, 0x02)));

        // Assert
        Assert.Equal(new[] { 1, 2 }, events.Select(item => item.PressCount));
    }

    [Fact]
    public void WhenHoldReleaseArrivesAfterTheTimeoutEndedTheHold_ThenItIsIgnored()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));
        _time.Advance(ShellyBluButton.HoldTimeout);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x81)));

        // Assert
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease }, events.Select(item => item.ButtonState));
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenHoldReleaseArrivesAfterATimeoutAndAnotherPress_ThenALongReleaseIsPublished()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));
        _time.Advance(ShellyBluButton.HoldTimeout);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x01)));

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(3, 0x3A, 0x81)));

        // Assert
        Assert.Equal(
            new[] { ButtonState.Down, ButtonState.LongRelease, ButtonState.Release, ButtonState.LongRelease },
            events.Select(item => item.ButtonState));
    }

    [Fact]
    public void WhenTheHoldPressRepeats_ThenTheTimeoutCountsFromTheLastHoldPress()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));
        _time.Advance(TimeSpan.FromSeconds(50));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x80)));

        // Act
        _time.Advance(TimeSpan.FromSeconds(10));
        var statesAt60Seconds = events.Select(item => item.ButtonState).ToArray();
        _time.Advance(TimeSpan.FromSeconds(49));
        var statesAt109Seconds = events.Select(item => item.ButtonState).ToArray();
        _time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        Assert.Equal(new[] { ButtonState.Down }, statesAt60Seconds);
        Assert.Equal(new[] { ButtonState.Down }, statesAt109Seconds);
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease }, events.Select(item => item.ButtonState));
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenTheTimerOfAnEndedHoldStillFires_ThenTheNextHoldEndsAtItsOwnTimeout()
    {
        // Arrange
        var time = new NonDisposingTimeProvider(_time);
        var button = new ShellyBluButton(time, NullLogger<ShellyBluButton>.Instance) { MacAddress = MacAddress };
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));
        _time.Advance(TimeSpan.FromSeconds(10));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x81)));
        _time.Advance(TimeSpan.FromSeconds(20));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(3, 0x3A, 0x80)));

        // Act
        _time.Advance(TimeSpan.FromSeconds(30));
        var statesAfterTheStaleTimer = events.Select(item => item.ButtonState).ToArray();
        _time.Advance(TimeSpan.FromSeconds(30));

        // Assert
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease, ButtonState.Down }, statesAfterTheStaleTimer);
        Assert.Equal(
            new[] { ButtonState.Down, ButtonState.LongRelease, ButtonState.Down, ButtonState.LongRelease },
            events.Select(item => item.ButtonState));
    }

    [Fact]
    public void WhenASubscriberThrowsOnTheTimeoutLongRelease_ThenTheExceptionIsLoggedAndTheButtonIsReleased()
    {
        // Arrange
        var logger = new RecordingLogger();
        var button = new ShellyBluButton(_time, logger) { MacAddress = MacAddress };
        button.Subscribe(published =>
        {
            if (published.ButtonState == ButtonState.LongRelease)
                throw new InvalidOperationException("Subscriber failed");
        });
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));

        // Act
        _time.Advance(ShellyBluButton.HoldTimeout);

        // Assert
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Warning && entry.Exception is InvalidOperationException);
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenASubscriberThrowsOnTheDown_ThenTheHoldStillTimesOut()
    {
        // Arrange
        var button = CreateButton();
        var events = new List<ButtonEvent>();
        button.Subscribe(published =>
        {
            events.Add(published);
            if (published.ButtonState == ButtonState.Down)
                throw new InvalidOperationException("Subscriber failed");
        });

        // Act
        var exception = Xunit.Record.Exception(() => button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80))));
        _time.Advance(ShellyBluButton.HoldTimeout);

        // Assert
        Assert.IsType<InvalidOperationException>(exception);
        Assert.Equal(new[] { ButtonState.Down, ButtonState.LongRelease }, events.Select(item => item.ButtonState));
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public void WhenAPacketIsAccepted_ThenTimestampAndLastUpdatedAreTheReceiveTime()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        var receivedAt = _time.GetUtcNow().AddSeconds(-5);

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01), receivedAt: receivedAt));

        // Assert
        Assert.Equal(receivedAt, Assert.Single(events).Timestamp);
        Assert.Equal(receivedAt, button.LastUpdated);
    }

    [Fact]
    public void WhenAHoldEnds_ThenPressCountIsOneDuringTheLongReleaseEvent()
    {
        // Arrange
        var button = CreateButton();
        var pressCountsDuringLongRelease = new List<int?>();
        button.Subscribe(published =>
        {
            if (published.ButtonState == ButtonState.LongRelease)
                pressCountsDuringLongRelease.Add(button.PressCount);
        });
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x81)));
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(3, 0x3A, 0x80)));
        _time.Advance(ShellyBluButton.HoldTimeout);

        // Assert
        Assert.Equal(new int?[] { 1, 1 }, pressCountsDuringLongRelease);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenAPacketWithOneButtonFollowsATwoButtonPacket_ThenTheStatusIsCleared()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01, 0x3A, 0x00)));

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(2, 0x3A, 0x01)));

        // Assert
        Assert.Single(events);
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenAnEncryptedPacketFollowsARejectedUnencryptedOne_ThenTheStatusIsCleared()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x01)));

        // Act
        button.ReceiveAdvertisement(Advertisement(Encrypted(1, 0x3A, 0x01)));

        // Assert
        Assert.Single(events);
        Assert.Null(button.StatusMessage);
    }

    [Fact]
    public void WhenAPacketIsRejected_ThenBatteryLastUpdatedAndLastGatewayStay()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        button.ReceiveAdvertisement(Advertisement(Encrypted(10, 0x01, 0x5A, 0x3A, 0x01), _garage));
        var acceptedAt = button.LastUpdated;
        _time.Advance(TimeSpan.FromSeconds(5));

        // Act
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x01, 0x32, 0x3A, 0x01), _kitchen, signalStrength: -80));

        // Assert
        Assert.NotNull(button.StatusMessage);
        Assert.Equal(0.9m, button.BatteryLevel);
        Assert.Equal(acceptedAt, button.LastUpdated);
        Assert.Equal("Garage", button.LastGateway);
        Assert.Equal(-60, button.SignalStrength);
    }

    [Fact]
    public async Task WhenTheMacAddressChangesDuringAHold_ThenTheHoldEndsSilently()
    {
        // Arrange
        var button = CreateButton();
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(BTHomeTestPackets.Plain(1, 0x3A, 0x80)));
        button.MacAddress = "7c:c6:b6:12:34:56";

        // Act
        await button.ApplyConfigurationAsync(CancellationToken.None);
        _time.Advance(ShellyBluButton.HoldTimeout);

        // Assert
        Assert.Equal(new[] { ButtonState.Down }, events.Select(item => item.ButtonState));
        Assert.Equal(ButtonState.None, button.ButtonState);
        Assert.Null(button.PressCount);
    }

    [Fact]
    public void WhenTheKeyChangesDuringAHold_ThenTheHoldEndsSilently()
    {
        // Arrange
        var button = CreateButton(encryptionKey: EncryptionKey);
        var events = Record(button);
        button.ReceiveAdvertisement(Advertisement(Encrypted(1, 0x3A, 0x80)));
        button.EncryptionKey = EncryptionKey.ToUpperInvariant();

        // Act
        _ = button.NormalizedMacAddress;
        _time.Advance(ShellyBluButton.HoldTimeout);

        // Assert
        Assert.Equal(new[] { ButtonState.Down }, events.Select(item => item.ButtonState));
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    /// <summary>A time provider whose timers keep running after Dispose, like a timer whose callback was already queued.</summary>
    private sealed class NonDisposingTimeProvider(FakeTimeProvider inner) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

        public override long GetTimestamp() => inner.GetTimestamp();

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new NonDisposingTimer(inner.CreateTimer(callback, state, dueTime, period));

        private sealed class NonDisposingTimer(ITimer timer) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingLogger : ILogger<ShellyBluButton>
    {
        public ConcurrentQueue<(LogLevel Level, Exception? Exception)> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, exception));
    }
}
