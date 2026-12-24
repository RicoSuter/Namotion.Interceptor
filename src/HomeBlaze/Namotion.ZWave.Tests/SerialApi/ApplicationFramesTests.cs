using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.SerialApi;

namespace Namotion.ZWave.Tests.SerialApi;

public class ApplicationFramesTests
{
    [Fact]
    public void WhenAnApplicationCommandIsParsed_ThenTheSourceAndTheCommandAreReturned()
    {
        // Act
        var parsed = ApplicationFrames.TryParseApplicationCommand(
            new DataFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, [0x00, 0x14, 0x03, 0x25, 0x03, 0xFF, 0xB5]),
            out var sourceNodeId,
            out var command);

        // Assert
        Assert.True(parsed);
        Assert.Equal(0x14, sourceNodeId);
        Assert.Equal(new byte[] { 0x25, 0x03, 0xFF }, command.ToArray());
    }

    [Fact]
    public void WhenABridgeApplicationCommandIsParsed_ThenTheSourceFollowsTheDestination()
    {
        // Act
        var parsed = ApplicationFrames.TryParseApplicationCommand(
            new DataFrame(FrameType.Request, FunctionId.ApplicationCommandHandlerBridge, [0x00, 0x01, 0x14, 0x02, 0x20, 0x02, 0x00]),
            out var sourceNodeId,
            out var command);

        // Assert
        Assert.True(parsed);
        Assert.Equal(0x14, sourceNodeId);
        Assert.Equal(new byte[] { 0x20, 0x02 }, command.ToArray());
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x00, 0x14 })]
    [InlineData(new byte[] { 0x00, 0x14, 0x04, 0x25, 0x03, 0xFF })]
    public void WhenAnApplicationCommandIsTruncated_ThenParsingFails(byte[] payload)
    {
        // Act
        var parsed = ApplicationFrames.TryParseApplicationCommand(new DataFrame(FrameType.Request, FunctionId.ApplicationCommandHandler, payload), out _, out _);

        // Assert
        Assert.False(parsed);
    }

    [Fact]
    public void WhenNodeInformationIsParsed_ThenTheDeviceClassesAndCommandClassesAreReturned()
    {
        // Act
        var parsed = ApplicationFrames.TryParseNodeInformation(
            [0x84, 0x14, 0x06, 0x04, 0x10, 0x01, 0x25, 0x72, 0x86],
            out var nodeInformation);

        // Assert
        Assert.True(parsed);
        Assert.Equal(0x14, nodeInformation.NodeId);
        Assert.Equal(0x04, nodeInformation.BasicDeviceClass);
        Assert.Equal(0x10, nodeInformation.GenericDeviceClass);
        Assert.Equal(0x01, nodeInformation.SpecificDeviceClass);
        Assert.Equal(new[] { ZWaveCommandClassId.SwitchBinary, ZWaveCommandClassId.ManufacturerSpecific, ZWaveCommandClassId.Version }, nodeInformation.CommandClasses.Supported);
    }

    [Theory]
    [InlineData(new byte[] { 0x81, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x84, 0x14 })]
    [InlineData(new byte[] { 0x84, 0x14, 0x05, 0x04, 0x10 })]
    [InlineData(new byte[] { 0x84, 0x14, 0x02, 0x04, 0x10 })]
    public void WhenAnUpdateIsNoCompleteNodeInformation_ThenParsingFails(byte[] payload)
    {
        // Act
        var parsed = ApplicationFrames.TryParseNodeInformation(payload, out _);

        // Assert
        Assert.False(parsed);
    }

    [Fact]
    public void WhenProtocolInfoOfAListeningSwitchIsParsed_ThenAllFieldsAreRead()
    {
        // Act
        var parsed = ApplicationFrames.TryParseProtocolInfo([0xD3, 0x9C, 0x01, 0x04, 0x10, 0x01], out var info);

        // Assert
        Assert.True(parsed);
        Assert.NotNull(info);
        Assert.True(info.IsListening);
        Assert.True(info.IsRouting);
        Assert.False(info.IsFrequentListening);
        Assert.Equal(3, info.ProtocolVersion);
        Assert.True(info.SupportsBeaming);
        Assert.False(info.IsController);
        Assert.Equal(0x04, info.BasicDeviceClass);
        Assert.Equal(0x10, info.GenericDeviceClass);
        Assert.Equal(0x01, info.SpecificDeviceClass);
    }

    [Fact]
    public void WhenProtocolInfoHasNoSpecificDeviceClass_ThenItIsZeroAndFiveBytesSuffice()
    {
        // Act
        var parsed = ApplicationFrames.TryParseProtocolInfo([0x53, 0x18, 0x00, 0x04, 0x07], out var info);

        // Assert
        Assert.True(parsed);
        Assert.NotNull(info);
        Assert.False(info.IsListening);
        Assert.Equal(0x07, info.GenericDeviceClass);
        Assert.Equal(0, info.SpecificDeviceClass);
    }

    [Theory]
    [InlineData(new byte[] { 0xD3, 0x9C, 0x01, 0x04 })]
    [InlineData(new byte[] { 0xD3, 0x9C, 0x01, 0x04, 0x00, 0x00 })]
    [InlineData(new byte[] { 0xD3, 0x9C, 0x01, 0x04, 0x10 })]
    public void WhenProtocolInfoIsTruncatedOrNamesNoNode_ThenParsingFails(byte[] payload)
    {
        // Act
        var parsed = ApplicationFrames.TryParseProtocolInfo(payload, out _);

        // Assert
        Assert.False(parsed);
    }
}
