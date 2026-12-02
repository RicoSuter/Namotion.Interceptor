extern alias ZWaveProbeApp;

using Namotion.Interceptor.Testing;
using Namotion.ZWave.CommandClasses;
using Namotion.ZWave.Tests.Hardware;
using Namotion.ZWave.Tests.Testing.Simulation;
using Xunit.Abstractions;
using ZWaveProbeApp::Namotion.ZWave.Probe;

namespace Namotion.ZWave.Tests.Probe;

public sealed class ZWaveProbeTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TimeSpan ListenTime = TimeSpan.FromSeconds(77);

    private readonly string _cacheDirectory = Path.Combine(Path.GetTempPath(), "zwave-probe-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cacheDirectory))
        {
            Directory.Delete(_cacheDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task WhenTheProbeRunsWithoutInterview_ThenNoFrameReachesAnyNode()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        var run = RunAsync(simulator, new HashSet<byte>());
        await simulator.Time.WaitForTimerAsync(ListenTime);
        simulator.Time.Advance(ListenTime);
        var result = await run.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Contains((byte)20, result.Nodes.Keys);
        Assert.Equal(0, result.FramesSentToDevices);
        Assert.Empty(simulator.Nodes[20].Received);
    }

    [Fact]
    public async Task WhenTheProbeInterviewsANode_ThenTheNodeIsCompleteAndReceivedOnlyGets()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        var result = await RunUntilSwitchIsReadAsync(simulator);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, result.Nodes[20].InterviewStage);
        Assert.Contains(new SentFrame(20, "NoOperation"), result.SentFrames);
        Assert.Contains(new SentFrame(20, "RequestNodeInfo"), result.SentFrames);
        Assert.All(
            simulator.Nodes[20].Received,
            received => Assert.True(received.Command.CommandClass == ZWaveCommandClassId.NoOperation || received.Command.GetType().Name.EndsWith("Get", StringComparison.Ordinal), received.Command.ToString()));
    }

    [Fact]
    public async Task WhenTheProbeInterviewsANodeWhoseLifelineMissesTheController_ThenTheLifelineIsOnlyRead()
    {
        // Arrange
        var simulator = new SimulatedController(SimulatedNodes.ZWavePlusSwitchWithLifeline(20, 5, 7));

        // Act
        var result = await RunUntilSwitchIsReadAsync(simulator);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, result.Nodes[20].InterviewStage);
        Assert.Contains(simulator.Nodes[20].Received, received => received.Command is AssociationGet);
        Assert.DoesNotContain(simulator.Nodes[20].Received, received => received.Command is AssociationSet or MultiChannelAssociationSet);
    }

    [Fact]
    public async Task WhenTheProbeRunsAgainWithTheCache_ThenTheRestoredNodeOnlyReadsItsCurrentValues()
    {
        // Arrange
        await RunUntilSwitchIsReadAsync(new SimulatedController(SimulatedNodes.BinarySwitch(20)));
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(20));

        // Act
        var result = await RunUntilSwitchIsReadAsync(simulator);

        // Assert
        Assert.Equal(ZWaveInterviewStage.Complete, result.Nodes[20].InterviewStage);
        Assert.Equal([new SentFrame(20, "SwitchBinaryGet [2502]")], result.SentFrames);
    }

    private async Task<ZWaveProbeResult> RunUntilSwitchIsReadAsync(SimulatedController simulator)
    {
        var run = RunAsync(simulator, new HashSet<byte> { 20 });
        await AsyncTestHelpers.WaitUntilAsync(() => simulator.Nodes[20].Received.Any(received => received.Command is SwitchBinaryGet));
        await simulator.Time.WaitForTimerAsync(ListenTime);
        simulator.Time.Advance(ListenTime);
        return await run.WaitAsync(TestTimeouts.Default);
    }

    private async Task<ZWaveProbeResult> RunAsync(SimulatedController simulator, IReadOnlySet<byte> interviewNodeIds)
    {
        var writer = new StringWriter();
        var options = new ZWaveProbeOptions("simulated")
        {
            InterviewNodeIds = interviewNodeIds,
            CacheDirectory = _cacheDirectory,
            ListenTime = ListenTime,
            TimeProvider = simulator.Time
        };
        try
        {
            return await ZWaveProbe.RunAsync(simulator, options, new TestOutputLoggerFactory(output), writer, CancellationToken.None);
        }
        finally
        {
            output.WriteLine(writer.ToString());
        }
    }
}
