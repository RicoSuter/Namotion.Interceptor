using System.Text.Json.Nodes;
using HomeBlaze.Abstractions.Inputs;
using Microsoft.Extensions.Logging;
using Namotion.Devices.Matter.Devices;
using Namotion.Interceptor.Testing;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Devices;

public class MatterButtonTests
{
    private static Task<MatterTestSession> StartAsync(uint featureMap) => MatterTestSession.StartAsync(new MatterNodeBuilder(2)
        .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
        .Attribute(1, Switch.Id, Globals.Attributes.FeatureMap, featureMap)
        .Build());

    private static IDisposable Record(MatterButton button, List<ButtonState> states)
        => button.Subscribe(new ButtonObserver(buttonEvent =>
        {
            lock (states)
            {
                states.Add(buttonEvent.ButtonState);
            }
        }));

    private static Task SendSwitchEventAsync(MatterTestSession session, uint eventId, ulong eventNumber, JsonObject data)
        => session.SendAndWaitAsync("node_event", new JsonObject
        {
            ["node_id"] = 2, ["endpoint_id"] = 1, ["cluster_id"] = 59, ["event_id"] = eventId, ["event_number"] = eventNumber,
            ["priority"] = 1, ["timestamp"] = 1000, ["timestamp_type"] = 0, ["data"] = data
        });

    [Fact]
    public async Task WhenSwitchReportsPressesAndReleases_ThenButtonPublishesTheirStates()
    {
        // Arrange
        await using var session = await StartAsync(featureMap: 0b1110);
        var button = (MatterButton)session.Controller.Nodes[2].Devices[1];
        var states = new List<ButtonState>();
        using var subscription = Record(button, states);

        // Act
        await SendSwitchEventAsync(session, Switch.Events.InitialPress, 1, new JsonObject { ["newPosition"] = 1 });
        await SendSwitchEventAsync(session, Switch.Events.LongPress, 2, new JsonObject { ["newPosition"] = 1 });
        await SendSwitchEventAsync(session, Switch.Events.LongRelease, 3, new JsonObject { ["previousPosition"] = 1 });
        await SendSwitchEventAsync(session, Switch.Events.InitialPress, 4, new JsonObject { ["newPosition"] = 1 });
        await SendSwitchEventAsync(session, Switch.Events.ShortRelease, 5, new JsonObject { ["previousPosition"] = 1 });
        await SendSwitchEventAsync(session, Switch.Events.MultiPressOngoing, 6, new JsonObject { ["newPosition"] = 1, ["currentNumberOfPressesCounted"] = 2 });
        await SendSwitchEventAsync(session, Switch.Events.MultiPressComplete, 7, new JsonObject { ["previousPosition"] = 1, ["totalNumberOfPressesCounted"] = 2 });

        // Assert
        Assert.Equal([ButtonState.Down, ButtonState.Repeat, ButtonState.LongRelease, ButtonState.Down, ButtonState.Release], states);
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public async Task WhenSwitchIsPressed_ThenButtonStateIsDownUntilTheRelease()
    {
        // Arrange
        await using var session = await StartAsync(featureMap: 0b1110);
        var button = (MatterButton)session.Controller.Nodes[2].Devices[1];
        var statesDuringRelease = new List<ButtonState?>();
        using var subscription = button.Subscribe(new ButtonObserver(_ => statesDuringRelease.Add(button.ButtonState)));

        // Act
        await SendSwitchEventAsync(session, Switch.Events.InitialPress, 1, new JsonObject { ["newPosition"] = 1 });
        var stateAfterPress = button.ButtonState;
        await SendSwitchEventAsync(session, Switch.Events.ShortRelease, 2, new JsonObject { ["previousPosition"] = 1 });

        // Assert
        Assert.Equal(ButtonState.Down, stateAfterPress);
        Assert.Equal([ButtonState.Down, ButtonState.Release], statesDuringRelease);
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public async Task WhenUnavailableSwitchReportsAPress_ThenThePressIsPublishedAndButtonStateStaysNull()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(new MatterNodeBuilder(2)
            .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
            .Attribute(1, Switch.Id, Globals.Attributes.FeatureMap, 0b1110)
            .Unavailable()
            .Build());
        var button = (MatterButton)session.Controller.Nodes[2].Devices[1];
        var states = new List<ButtonState>();
        using var subscription = Record(button, states);

        // Act
        await SendSwitchEventAsync(session, Switch.Events.InitialPress, 1, new JsonObject { ["newPosition"] = 1 });

        // Assert
        Assert.Equal([ButtonState.Down], states);
        Assert.Null(button.ButtonState);
    }

    [Fact]
    public async Task WhenNodeIsAvailableAgain_ThenButtonStateIsNone()
    {
        // Arrange
        var node = new MatterNodeBuilder(2)
            .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
            .Attribute(1, Switch.Id, Globals.Attributes.FeatureMap, 0b1110);
        await using var session = await MatterTestSession.StartAsync(node.Build());
        var button = (MatterButton)session.Controller.Nodes[2].Devices[1];
        var stateWhenConnected = button.ButtonState;
        await session.SendAndWaitAsync("node_updated", node.Unavailable().Build());
        var stateWhileUnavailable = button.ButtonState;

        // Act
        await session.SendAndWaitAsync("node_updated", new MatterNodeBuilder(2)
            .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
            .Attribute(1, Switch.Id, Globals.Attributes.FeatureMap, 0b1110)
            .Build());

        // Assert
        Assert.Equal(ButtonState.None, stateWhenConnected);
        Assert.Null(stateWhileUnavailable);
        Assert.Equal(ButtonState.None, button.ButtonState);
    }

    [Fact]
    public async Task WhenButtonObserverThrows_ThenItIsLoggedAndEveryObserverStillGetsEveryEvent()
    {
        // Arrange
        var logger = new RecordingLogger<MatterController>();
        await using var session = await MatterTestSession.StartAsync(logger, new MatterNodeBuilder(2)
            .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
            .Attribute(1, Switch.Id, Globals.Attributes.FeatureMap, 0b1110)
            .Build());
        var button = (MatterButton)session.Controller.Nodes[2].Devices[1];
        var throwingCalls = 0;
        using var throwing = button.Subscribe(new ButtonObserver(_ =>
        {
            throwingCalls++;
            throw new InvalidOperationException("observer");
        }));
        var states = new List<ButtonState>();
        using var recording = Record(button, states);

        // Act
        await SendSwitchEventAsync(session, Switch.Events.InitialPress, 1, new JsonObject { ["newPosition"] = 1 });
        await SendSwitchEventAsync(session, Switch.Events.ShortRelease, 2, new JsonObject { ["previousPosition"] = 1 });

        // Assert
        Assert.True(session.Controller.IsConnected);
        Assert.Equal([ButtonState.Down, ButtonState.Release], states);
        Assert.Equal(2, throwingCalls);
        Assert.Equal(ButtonState.None, button.ButtonState);
        var errors = logger.Entries.Where(entry => entry.Level == LogLevel.Error && entry.Exception?.Message == "observer").ToArray();
        Assert.Equal(2, errors.Length);
        Assert.All(errors, error => Assert.Contains(typeof(ButtonObserver).FullName!, error.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenButtonIsReplaced_ThenItsEventsComplete()
    {
        // Arrange
        await using var session = await StartAsync(featureMap: 0b1110);
        var button = (MatterButton)session.Controller.Nodes[2].Devices[1];
        var completed = new TaskCompletionSource();
        using var subscription = button.Subscribe(new ButtonObserver(_ => { }, () => completed.TrySetResult()));

        // Act
        await session.SendAndWaitAsync("node_updated", new MatterNodeBuilder(2).Endpoint(1, 0, [DeviceTypes.OnOffLight], Switch.Id).Build());

        // Assert
        await completed.Task.WaitAsync(TestTimeouts.Default);
        Assert.NotSame(button, session.Controller.Nodes[2].Devices[1]);
    }

    [Fact]
    public async Task WhenSwitchWithoutReleaseFeatureCompletesAMultiPress_ThenButtonPublishesRelease()
    {
        // Arrange
        await using var session = await StartAsync(featureMap: 0b10010);
        var states = new List<ButtonState>();
        using var subscription = Record((MatterButton)session.Controller.Nodes[2].Devices[1], states);

        // Act
        await SendSwitchEventAsync(session, Switch.Events.InitialPress, 1, new JsonObject { ["newPosition"] = 1 });
        await SendSwitchEventAsync(session, Switch.Events.MultiPressComplete, 2, new JsonObject { ["previousPosition"] = 1, ["totalNumberOfPressesCounted"] = 1 });

        // Assert
        Assert.Equal([ButtonState.Down, ButtonState.Release], states);
    }

    [Fact]
    public async Task WhenNodeBecomesUnavailable_ThenButtonStateIsNull()
    {
        // Arrange
        await using var session = await StartAsync(featureMap: 0b1110);
        var button = (MatterButton)session.Controller.Nodes[2].Devices[1];
        await SendSwitchEventAsync(session, Switch.Events.InitialPress, 1, new JsonObject { ["newPosition"] = 1 });

        // Act
        await session.SendAndWaitAsync("node_updated", new MatterNodeBuilder(2)
            .Endpoint(1, 0, [DeviceTypes.GenericSwitch], Switch.Id)
            .Attribute(1, Switch.Id, Globals.Attributes.FeatureMap, 0b1110)
            .Unavailable()
            .Build());

        // Assert
        Assert.Null(button.ButtonState);
    }

    private sealed class ButtonObserver(Action<ButtonEvent> onNext, Action? onCompleted = null) : IObserver<ButtonEvent>
    {
        public void OnNext(ButtonEvent value) => onNext(value);

        public void OnError(Exception error)
        {
            // The button never fails its stream.
        }

        public void OnCompleted() => onCompleted?.Invoke();
    }
}
