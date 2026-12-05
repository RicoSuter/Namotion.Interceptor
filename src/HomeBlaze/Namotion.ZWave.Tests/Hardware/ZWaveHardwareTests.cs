extern alias ZWaveProbeApp;

using Namotion.ZWave.Transport;
using Xunit.Abstractions;
using ZWaveProbeApp::Namotion.ZWave.Probe;

namespace Namotion.ZWave.Tests.Hardware;

[Trait("Category", "Hardware")]
public class ZWaveHardwareTests(ITestOutputHelper output)
{
    [ZWaveHardwareFact]
    public async Task WhenConnectedToARealController_ThenItReportsItsNetwork()
    {
        // Arrange
        var port = Environment.GetEnvironmentVariable(ZWaveHardwareFactAttribute.PortVariable)!;

        // No active nodes, so that the controller sends nothing to the devices on its own: the test only reads.
        var options = new ZWaveControllerOptions { ActiveNodeIds = new HashSet<byte>() };

        // Act
        await using var controller = await ZWaveController.ConnectAsync(new SerialTransport(port), options, new TestOutputLoggerFactory(output));

        // Assert
        output.WriteLine($"Library: {controller.LibraryVersion} ({controller.LibraryType})");
        output.WriteLine($"Serial API: {controller.SerialApiVersion}, manufacturer 0x{controller.ManufacturerId:X4}, product type 0x{controller.ProductType:X4}, product 0x{controller.ProductId:X4}");
        // The home ID identifies the maintainer's network, so the shared output never shows it.
        output.WriteLine($"Home ID: {(controller.HomeId == 0 ? "not set" : "set (redacted)")}, own node ID: {controller.OwnNodeId}, capabilities: {controller.Capabilities}");
        foreach (var node in controller.Nodes.Values.OrderBy(node => node.Id))
        {
            output.WriteLine($"Node {node.Id}: generic class 0x{node.ProtocolInfo.GenericDeviceClass:X2}, listening {node.ProtocolInfo.IsListening}, status {node.Status}");
        }

        Assert.NotEqual(0u, controller.HomeId);
        Assert.Contains(controller.OwnNodeId, controller.Nodes.Keys);
    }

    [ZWaveHardwareFact]
    public async Task WhenTheProbeRunsReadOnly_ThenItSendsNoFrameToAnyDeviceAndListsTheNodes()
    {
        // Arrange
        var port = Environment.GetEnvironmentVariable(ZWaveHardwareFactAttribute.PortVariable)!;
        var writer = new StringWriter();

        // Act
        var result = await ZWaveProbe.RunAsync(new ZWaveProbeOptions(port) { ListenTime = TimeSpan.FromSeconds(10) }, new TestOutputLoggerFactory(output), writer, CancellationToken.None);

        // Assert
        output.WriteLine(writer.ToString());
        Assert.NotEmpty(result.Nodes);
        Assert.Equal(0, result.FramesSentToDevices);
    }

    [ZWaveHardwareInterviewFact]
    public async Task WhenTheProbeInterviewsTheApprovedNodes_ThenTheyAreComplete()
    {
        // Arrange
        var port = Environment.GetEnvironmentVariable(ZWaveHardwareFactAttribute.PortVariable)!;
        var nodeIds = ZWaveHardwareInterviewFactAttribute.GetNodeIds();

        // Kept between runs, so that a second run shows the nodes restored from the cache.
        var cache = Path.Combine(Path.GetTempPath(), "zwave-hardware-cache");
        var writer = new StringWriter();

        // Act
        var result = await ZWaveProbe.RunAsync(new ZWaveProbeOptions(port) { InterviewNodeIds = nodeIds, CacheDirectory = cache, ListenTime = TimeSpan.FromSeconds(30) }, new TestOutputLoggerFactory(output), writer, CancellationToken.None);

        // Assert
        output.WriteLine(writer.ToString());
        Assert.All(result.SentFrames, frame => Assert.Contains(frame.NodeId, nodeIds));
        foreach (var nodeId in nodeIds)
        {
            Assert.Equal(ZWaveInterviewStage.Complete, result.Nodes[nodeId].InterviewStage);
        }
    }
}
