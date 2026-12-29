using HomeBlaze.Abstractions.Inputs;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Devices.Shelly.Status;
using Namotion.Devices.Shelly.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Testing;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Bluetooth;

public class ShellyBluButtonRoutingTests
{
    private const string MacAddress = "7C:C6:B6:12:34:56";

    private readonly FakeTimeProvider _time = new();
    private readonly RecordingLogger<ShellyDevice> _logger = new();
    private readonly IInterceptorSubjectContext _context = InterceptorSubjectContext.Create().WithRegistry();

    private ShellyDevice CreateGateway(bool isAttached = true)
    {
        var gateway = new ShellyDevice(new TestHttpClientFactory(), _logger) { Name = "Garage", HostAddress = "192.0.2.10", TimeProvider = _time };
        if (isAttached)
            ((IInterceptorSubject)gateway).Context.AddFallbackContext(_context);
        return gateway;
    }

    private ShellyBluButton CreateButton(string macAddress = MacAddress, bool isAttached = true)
    {
        var button = new ShellyBluButton(_time, NullLogger<ShellyBluButton>.Instance) { MacAddress = macAddress };
        if (isAttached)
            ((IInterceptorSubject)button).Context.AddFallbackContext(_context);
        return button;
    }

    private static List<ButtonEvent> Record(ShellyBluButton button)
    {
        var events = new List<ButtonEvent>();
        button.Subscribe(events.Add);
        return events;
    }

    private static void Press(ShellyDevice gateway, byte packetId, string macAddress = MacAddress) =>
        gateway.BluetoothRelay.Receive(ShellyBluetoothEvents.DataElement(macAddress, BTHomeTestPackets.Plain(packetId, 0x3A, 0x01)));

    [Fact]
    public void WhenAScriptSendsABluetoothEvent_ThenTheButtonInTheRegistryPublishesThePress()
    {
        // Arrange
        var gateway = CreateGateway();
        var button = CreateButton();
        var otherButton = CreateButton("7C:C6:B6:12:34:57");
        var events = Record(button);
        var otherEvents = Record(otherButton);

        // Act
        new ShellyWebSocketClient(gateway, _logger).HandleMessage(ShellyBluetoothEvents.Notification(
            ShellyBluetoothEvents.Data(MacAddress, BTHomeTestPackets.Plain(1, 0x3A, 0x01)), component: "script:4"));

        // Assert
        Assert.Equal(ButtonState.Release, Assert.Single(events).ButtonState);
        Assert.Empty(otherEvents);
        Assert.Equal("Garage", button.LastGateway);
    }

    [Fact]
    public void WhenTheStructureIsUnchanged_ThenTheButtonListIsReused()
    {
        // Arrange
        var gateway = CreateGateway();
        CreateButton();

        // Act
        var first = gateway.BluetoothRelay.GetBluButtons();
        var second = gateway.BluetoothRelay.GetBluButtons();

        // Assert
        Assert.Single(first);
        Assert.Same(first, second);
    }

    [Fact]
    public void WhenAStructuralChangeIsInProgress_ThenTheButtonListIsNotCached()
    {
        // Arrange
        var button = CreateButton(isAttached: false);
        var registry = new InProgressRegistry(button);
        var gateway = CreateGateway(isAttached: false);
        ((IInterceptorSubject)gateway).Context.AddFallbackContext(
            InterceptorSubjectContext.Create().WithService<ISubjectRegistry>(() => registry));

        // Act
        var first = gateway.BluetoothRelay.GetBluButtons();
        var second = gateway.BluetoothRelay.GetBluButtons();

        // Assert
        Assert.Same(button, Assert.Single(first));
        Assert.Same(button, Assert.Single(second));
        Assert.NotSame(first, second);
    }

    [Fact]
    public void WhenAButtonIsAdded_ThenTheListIsRebuiltAndTheButtonReceivesTheNextPress()
    {
        // Arrange
        var gateway = CreateGateway();
        var listBefore = gateway.BluetoothRelay.GetBluButtons();
        var button = CreateButton();
        var events = Record(button);

        // Act
        Press(gateway, 1);

        // Assert
        Assert.Empty(listBefore);
        Assert.NotSame(listBefore, gateway.BluetoothRelay.GetBluButtons());
        Assert.Single(events);
    }

    [Fact]
    public void WhenAButtonIsRemovedFromTheGraph_ThenItNoLongerReceives()
    {
        // Arrange
        var gateway = CreateGateway();
        var button = CreateButton();
        var events = Record(button);
        Press(gateway, 1);

        // Act
        ((IInterceptorSubject)button).Context.RemoveFallbackContext(_context);
        Press(gateway, 2);

        // Assert
        Assert.Single(events);
    }

    [Fact]
    public void WhenTheMacAddressOfAButtonChanges_ThenItReceivesTheNewAddressWithoutAStructureChange()
    {
        // Arrange
        var gateway = CreateGateway();
        var button = CreateButton("7C:C6:B6:12:34:57");
        var events = Record(button);
        var listBefore = gateway.BluetoothRelay.GetBluButtons();

        // Act
        button.MacAddress = MacAddress;
        Press(gateway, 1);

        // Assert
        Assert.Same(listBefore, gateway.BluetoothRelay.GetBluButtons());
        Assert.Single(events);
    }

    [Fact]
    public void WhenAButtonThrows_ThenTheOtherButtonsStillReceiveAndOneWarningIsLogged()
    {
        // Arrange
        var gateway = CreateGateway();
        var throwingButton = CreateButton();
        throwingButton.Subscribe(_ => throw new InvalidOperationException("Rule failed"));
        var button = CreateButton();
        var events = Record(button);

        // Act
        Press(gateway, 1);
        Press(gateway, 2);

        // Assert
        Assert.Equal(2, events.Count);
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public void WhenThereIsNoRegistry_ThenNothingIsRoutedButAButtonWiredByHandReceives()
    {
        // Arrange
        var gateway = CreateGateway(isAttached: false);
        var routedButton = CreateButton(isAttached: false);
        var routedEvents = Record(routedButton);
        var wiredButton = CreateButton(isAttached: false);
        var wiredEvents = Record(wiredButton);
        using var subscription = gateway.Subscribe(wiredButton.ReceiveAdvertisement);

        // Act
        Press(gateway, 1);

        // Assert
        Assert.Empty(gateway.BluetoothRelay.GetBluButtons());
        Assert.Empty(routedEvents);
        Assert.Single(wiredEvents);
    }

    [Fact]
    public void WhenAButtonIsWiredByHandAndThroughTheRegistry_ThenThePressIsPublishedOnce()
    {
        // Arrange
        var gateway = CreateGateway();
        var button = CreateButton();
        var events = Record(button);
        using var subscription = gateway.Subscribe(button.ReceiveAdvertisement);

        // Act
        Press(gateway, 1);

        // Assert
        Assert.Single(events);
    }

    private sealed class InProgressRegistry(IInterceptorSubject subject) : ISubjectRegistry
    {
        public IReadOnlyDictionary<IInterceptorSubject, RegisteredSubject> KnownSubjects { get; } =
            new Dictionary<IInterceptorSubject, RegisteredSubject> { [subject] = new RegisteredSubject(subject) };

        public long StructureVersion => 1;

        public RegisteredSubject? TryGetRegisteredSubject(IInterceptorSubject subject) => KnownSubjects.GetValueOrDefault(subject);
    }
}
