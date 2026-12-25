using System.Text.Json.Nodes;
using Namotion.Devices.Matter.Clusters;
using Namotion.Matter.Clusters;
using Namotion.Matter.Testing;

namespace Namotion.Devices.Matter.Tests.Generator;

public class GeneratedCommandTests
{
    private static JsonObject CreateNode() => new MatterNodeBuilder(9)
        .Endpoint(1, 0, [DeviceTypes.WaterValve], ValveConfigurationAndControl.Id, Identify.Id, MediaPlayback.Id)
        .Build();

    private static T GetCluster<T>(MatterTestSession session, uint clusterId) where T : MatterCluster
        => (T)session.Controller.Nodes[9].Devices[1].Clusters[clusterId];

    private static async Task<JsonObject> ReadPayloadAsync(MatterTestSession session, string commandName)
    {
        var arguments = (await session.Server.ReadRequestAsync("device_command"))["args"]!;
        Assert.Equal(commandName, arguments["command_name"]!.GetValue<string>());
        return arguments["payload"]!.AsObject();
    }

    [Fact]
    public async Task WhenOptionalNullableDurationIsNull_ThenTheFieldIsLeftOut()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var valve = GetCluster<ValveConfigurationAndControlCluster>(session, ValveConfigurationAndControl.Id);

        // Act
        await valve.OpenAsync(null, null);

        // Assert
        Assert.False((await ReadPayloadAsync(session, "open")).ContainsKey("openDuration"));
    }

    [Fact]
    public async Task WhenDurationIsGiven_ThenItIsSentInSeconds()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var valve = GetCluster<ValveConfigurationAndControlCluster>(session, ValveConfigurationAndControl.Id);

        // Act
        await valve.OpenAsync(TimeSpan.FromMinutes(5), null);

        // Assert
        Assert.Equal(300, (await ReadPayloadAsync(session, "open"))["openDuration"]!.GetValue<int>());
    }

    [Fact]
    public async Task WhenRequestOverloadSetsANull_ThenTheNullIsSent()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var valve = GetCluster<ValveConfigurationAndControlCluster>(session, ValveConfigurationAndControl.Id);

        // Act
        await valve.OpenAsync(new ValveConfigurationAndControl.OpenRequest { OpenDuration = null });

        // Assert
        var payload = await ReadPayloadAsync(session, "open");
        Assert.True(payload.ContainsKey("openDuration"));
        Assert.Null(payload["openDuration"]);
    }

    [Fact]
    public async Task WhenConditionallyMandatoryNullableFieldIsNull_ThenTheNullIsSent()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var mediaPlayback = GetCluster<MediaPlaybackCluster>(session, MediaPlayback.Id);

        // Act
        await mediaPlayback.ActivateAudioTrackAsync("track", null);

        // Assert
        var payload = await ReadPayloadAsync(session, "activateAudioTrack");
        Assert.True(payload.ContainsKey("audioOutputIndex"));
        Assert.Null(payload["audioOutputIndex"]);
    }

    [Fact]
    public async Task WhenDurationIsOutsideTheWireRange_ThenTheErrorNamesTheParameter()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var identify = GetCluster<IdentifyCluster>(session, Identify.Id);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => identify.IdentifyAsync(TimeSpan.FromSeconds(70000)));
        Assert.Equal("identifyTime", exception.ParamName);
    }

    [Fact]
    public async Task WhenDurationHasAFractionOfASecond_ThenTheErrorNamesTheParameter()
    {
        // Arrange
        await using var session = await MatterTestSession.StartAsync(CreateNode());
        var valve = GetCluster<ValveConfigurationAndControlCluster>(session, ValveConfigurationAndControl.Id);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => valve.OpenAsync(TimeSpan.FromSeconds(1.5), null));
        Assert.Equal("openDuration", exception.ParamName);
    }
}
