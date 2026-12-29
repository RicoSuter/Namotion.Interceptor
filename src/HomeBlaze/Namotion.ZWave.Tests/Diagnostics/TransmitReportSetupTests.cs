using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.Diagnostics;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;
using Namotion.ZWave.Tests.Testing.Simulation;

namespace Namotion.ZWave.Tests.Diagnostics;

public class TransmitReportSetupTests
{
    [Fact]
    public async Task WhenTheStickDoesNotListSerialApiSetup_ThenNothingIsSentAndItIsLoggedOnce()
    {
        // Arrange
        var logger = new RecordingLogger();
        var stick = CreateStick(listsSerialApiSetup: false, getAnswer: [0x01, 0x02], setAnswer: [0x02, 0x01]);

        // Act
        await using var controller = await ConnectAsync(stick, readLinkDiagnostics: true, logger);

        // Assert
        Assert.Empty(SetupFrames(stick));
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Contains("does not list SerialApiSetup", Assert.Single(SetupLogs(logger)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheOptionIsOff_ThenNothingIsSent()
    {
        // Arrange
        var stick = CreateStick(listsSerialApiSetup: true, getAnswer: [0x01, 0x02], setAnswer: [0x02, 0x01]);

        // Act
        await using var controller = await ConnectAsync(stick, readLinkDiagnostics: false);

        // Assert
        Assert.Empty(SetupFrames(stick));
        Assert.False(controller.Network.Info.HasTransmitReports);
    }

    [Fact]
    public async Task WhenTheStickSupportsTheTransmitReport_ThenItIsEnabled()
    {
        // Arrange
        var stick = CreateStick(listsSerialApiSetup: true, getAnswer: [0x01, 0x02], setAnswer: [0x02, 0x01]);

        // Act
        await using var controller = await ConnectAsync(stick, readLinkDiagnostics: true);

        // Assert
        Assert.Equal([[0x01], [0x02, 0xFF]], SetupFrames(stick));
        Assert.True(controller.Network.Info.HasTransmitReports);
    }

    [Fact]
    public async Task WhenTheStickDoesNotListTheTransmitReport_ThenItIsNotEnabled()
    {
        // Arrange
        var logger = new RecordingLogger();
        var stick = CreateStick(listsSerialApiSetup: true, getAnswer: [0x01, 0x01], setAnswer: [0x02, 0x01]);

        // Act
        await using var controller = await ConnectAsync(stick, readLinkDiagnostics: true, logger);

        // Assert
        Assert.Equal([[0x01]], SetupFrames(stick));
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Single(SetupLogs(logger));
    }

    [Fact]
    public async Task WhenTheStickSaysTheSetupIsUnsupported_ThenItIsNotEnabled()
    {
        // Arrange
        var logger = new RecordingLogger();
        var stick = CreateStick(listsSerialApiSetup: true, getAnswer: [0x00, 0x01], setAnswer: [0x02, 0x01]);

        // Act
        await using var controller = await ConnectAsync(stick, readLinkDiagnostics: true, logger);

        // Assert
        Assert.Equal([[0x01]], SetupFrames(stick));
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Single(SetupLogs(logger));
    }

    [Fact]
    public async Task WhenTheStickRefusesToEnableTheTransmitReport_ThenItIsNotEnabled()
    {
        // Arrange
        var logger = new RecordingLogger();
        var stick = CreateStick(listsSerialApiSetup: true, getAnswer: [0x01, 0x02], setAnswer: [0x02, 0x00]);

        // Act
        await using var controller = await ConnectAsync(stick, readLinkDiagnostics: true, logger);

        // Assert
        Assert.Equal([[0x01], [0x02, 0xFF]], SetupFrames(stick));
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Single(SetupLogs(logger));
    }

    [Fact]
    public async Task WhenTheStickAnswersGarbage_ThenItIsNotEnabled()
    {
        // Arrange
        var logger = new RecordingLogger();
        var stick = CreateStick(listsSerialApiSetup: true, getAnswer: [0x55], setAnswer: [0x02, 0x01]);

        // Act
        await using var controller = await ConnectAsync(stick, readLinkDiagnostics: true, logger);

        // Assert
        Assert.Equal([[0x01]], SetupFrames(stick));
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Single(SetupLogs(logger));
    }

    [Fact]
    public async Task WhenTheStickDoesNotAnswerTheSetup_ThenTheConnectCompletesWithOneInformation()
    {
        // Arrange
        var logger = new RecordingLogger();
        var time = new TimerRecordingTimeProvider();
        var stick = CreateStick(listsSerialApiSetup: true, getAnswer: null, setAnswer: null);

        // Act
        var connect = ConnectAsync(stick, readLinkDiagnostics: true, logger, time);
        await time.WaitForTimerAsync(SerialApiDriver.DiagnosticResponseTimeout);
        time.Advance(SerialApiDriver.DiagnosticResponseTimeout);
        await using var controller = await connect.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Single(SetupLogs(logger));
    }

    [Fact]
    public async Task WhenTheStickRefusesTheSetup_ThenTheConnectCompletesWithOneInformation()
    {
        // Arrange
        var logger = new RecordingLogger();
        var simulator = new SimulatedController(SimulatedNodes.BinarySwitch(2)) { TransmitReport = new byte[TransmitReport.MinimumLength], SetupAnswer = SimulatedAnswer.Refused };

        // Act
        var connect = simulator.ConnectWithLinkDiagnosticsAsync(loggerFactory: new RecordingLoggerFactory(logger));
        await simulator.PassRetransmissionsAsync();
        await using var controller = await connect.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal([[0x01], [0x01], [0x01]], SetupFrames(simulator.Stick));
        Assert.False(controller.Network.Info.HasTransmitReports);
        Assert.Single(SetupLogs(logger));
    }

    private static FakeZWaveStick CreateStick(bool listsSerialApiSetup, byte[]? getAnswer, byte[]? setAnswer)
    {
        var stick = FakeZWaveStick.CreateWithController();

        // Bit n of the mask is function n + 1.
        var mask = new byte[32];
        if (listsSerialApiSetup)
        {
            mask[(FunctionId.SerialApiSetup - 1) / 8] = (byte)(1 << ((FunctionId.SerialApiSetup - 1) % 8));
        }

        stick.SetResponse(FunctionId.GetSerialApiCapabilities, [0x01, 0x02, 0x00, 0x86, 0x00, 0x01, 0x00, 0x5A, .. mask]);
        stick.RequestHandler = request =>
        {
            if (request.Function != FunctionId.SerialApiSetup)
            {
                return null;
            }

            var answer = request.Payload[0] == 0x01 ? getAnswer : setAnswer;
            return answer is null ? [] : [FrameEncoder.Encode(FrameType.Response, FunctionId.SerialApiSetup, answer)];
        };
        return stick;
    }

    private static Task<ZWaveController> ConnectAsync(FakeZWaveStick stick, bool readLinkDiagnostics, RecordingLogger? logger = null, TimeProvider? time = null)
    {
        var options = new ZWaveControllerOptions { ReadLinkDiagnostics = readLinkDiagnostics, StopNetworkManagementOnConnect = true, TimeProvider = time ?? new FakeTimeProvider() };
        return ZWaveController.ConnectAsync(stick, options, new RecordingLoggerFactory(logger ?? new RecordingLogger()));
    }

    private static byte[][] SetupFrames(FakeZWaveStick stick) =>
        stick.ReceivedDataFrames.Where(frame => frame.Function == FunctionId.SerialApiSetup).Select(frame => frame.Payload.ToArray()).ToArray();

    private static (LogLevel Level, string Message, Exception? Exception)[] SetupLogs(RecordingLogger logger) =>
        logger.Entries.Where(entry => entry.Level == LogLevel.Information && entry.Message.Contains("transmit report", StringComparison.OrdinalIgnoreCase)).ToArray();
}
