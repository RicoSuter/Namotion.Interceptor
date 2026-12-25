using System.Text.Json.Nodes;
using HomeBlaze.Abstractions.Inputs;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests;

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
        Assert.Equal(ButtonState.Release, button.ButtonState);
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

    private sealed class ButtonObserver(Action<ButtonEvent> onNext) : IObserver<ButtonEvent>
    {
        public void OnNext(ButtonEvent value) => onNext(value);

        public void OnError(Exception error)
        {
            // The button never fails its stream.
        }

        public void OnCompleted()
        {
            // The button never completes its stream.
        }
    }
}
