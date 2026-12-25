using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;

namespace Namotion.ZWave.Tests.SerialApi;

public class DiagnosticRequestTests
{
    private static readonly TimeSpan DiagnosticResponseTimeout = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task WhenADiagnosticRequestAndANormalRequestAreQueued_ThenTheNormalOneIsWrittenFirst()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.RequestHandler = request => request.Function == FunctionId.GetControllerId ? [] : null;
        stick.SetResponse(FunctionId.GetControllerVersion, 0x01);
        stick.SetResponse(FunctionId.GetControllerCapabilities, 0x02);
        await using var driver = await stick.StartDriverAsync();
        var held = driver.SendRequestAsync(FunctionId.GetControllerId, default, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        var diagnostic = driver.SendDiagnosticRequestAsync(FunctionId.GetControllerVersion, default, CancellationToken.None);
        var normal = driver.SendRequestAsync(FunctionId.GetControllerCapabilities, default, CancellationToken.None);
        stick.SendFrame(FrameType.Response, FunctionId.GetControllerId, 0x01);
        await Task.WhenAll(held, diagnostic, normal).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(
            new[] { FunctionId.GetControllerId, FunctionId.GetControllerCapabilities, FunctionId.GetControllerVersion },
            stick.ReceivedDataFrames.Select(frame => frame.Function));
    }

    [Fact]
    public async Task WhenTheStickDoesNotAnswerADiagnosticRequest_ThenItTimesOutAfterOneSecond()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.RequestHandler = request => request.Function == FunctionId.GetControllerVersion ? [] : null;
        stick.SetResponse(FunctionId.GetControllerId, 0x01);
        await using var driver = await stick.StartDriverAsync(time);

        // Act
        var diagnostic = driver.SendDiagnosticRequestAsync(FunctionId.GetControllerVersion, default, CancellationToken.None);
        await time.WaitForTimerAsync(DiagnosticResponseTimeout);
        time.Advance(DiagnosticResponseTimeout);
        var exception = await Record.ExceptionAsync(() => diagnostic.WaitAsync(TestTimeouts.Default));
        var next = await driver.SendRequestAsync(FunctionId.GetControllerId, default, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<ZWaveTimeoutException>(exception);
        Assert.Equal(FunctionId.GetControllerId, next.Function);
    }
}
