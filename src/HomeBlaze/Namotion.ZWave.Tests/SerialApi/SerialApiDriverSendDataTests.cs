using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;

namespace Namotion.ZWave.Tests.SerialApi;

// The clock is advanced only once the timer the step expects exists, as in SerialApiDriverRetransmissionTests.
public class SerialApiDriverSendDataTests
{
    private static readonly TimeSpan CallbackTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan AbortTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(10);
    private static readonly byte[] SwitchBinaryGet = [0x25, 0x02];

    [Fact]
    public async Task WhenSendDataIsAcceptedAndReported_ThenTheFrameHasTheCallbackIdAndTheStatusIsReturned()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync();

        // Act
        var send = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x00, 0x00, 0x02);
        var result = await send.WaitAsync(TestTimeouts.Default);

        // Assert
        // The stick's parser verified the checksum, so encoding the received payload again gives the written frame.
        Assert.Equal(
            new byte[] { 0x01, 0x09, 0x00, 0x13, 0x14, 0x02, 0x25, 0x02, 0x25, 0x01, 0xF0 },
            FrameEncoder.Encode(FrameType.Request, FunctionId.SendData, stick.ReceivedDataFrames[0].Payload));
        Assert.True(result.IsAccepted);
        Assert.Equal(ZWaveTransmitStatus.Ok, result.TransmitStatus);
    }

    [Fact]
    public async Task WhenImmediateRequestsAreQueuedBehindOthers_ThenTheyAreWrittenRightAfterTheRequestInFlightInTheirOrder()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync();
        var sends = new List<Task<SendDataResult>> { driver.SendDataAsync(2, SwitchBinaryGet, 0x25, CancellationToken.None) };
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        sends.Add(driver.SendDataAsync(3, SwitchBinaryGet, 0x25, CancellationToken.None));
        sends.Add(driver.SendDataAsync(4, SwitchBinaryGet, 0x25, CancellationToken.None));
        sends.Add(driver.SendDataAsync(20, SwitchBinaryGet, 0x25, immediate: true, CancellationToken.None));
        sends.Add(driver.SendDataAsync(21, SwitchBinaryGet, 0x25, immediate: true, CancellationToken.None));
        for (var written = 1; written <= sends.Count; written++)
        {
            await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == written);
            stick.SendFrame(FrameType.Request, FunctionId.SendData, stick.ReceivedDataFrames[^1].Payload[^1], 0x00, 0x00, 0x02);
        }

        await Task.WhenAll(sends).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 2, 20, 21, 3, 4 }, stick.ReceivedDataFrames.Select(frame => frame.Payload[0]));
    }

    [Fact]
    public async Task WhenTheNodeDoesNotAcknowledge_ThenTheNoAckStatusIsReturnedWithoutAnException()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync();

        // Act
        var send = driver.SendDataAsync(0x09, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x01);
        var result = await send.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.NoAck, result.TransmitStatus);
    }

    [Fact]
    public async Task WhenTheControllerDoesNotAcceptSendData_ThenNoCallbackIsAwaitedAndTheNextRequestIsWritten()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x00);
        stick.SetResponse(FunctionId.GetControllerId, 0xC0, 0xFF, 0xEE, 0x01, 0x01);
        await using var driver = await stick.StartDriverAsync();

        // Act
        var result = await driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var next = await driver.SendRequestAsync(FunctionId.GetControllerId, default, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(result.IsAccepted);
        Assert.Equal(FunctionId.GetControllerId, next.Function);
    }

    [Fact]
    public async Task WhenCallbackIdsReach255_ThenTheNextIdIsOne()
    {
        // Arrange
        var stick = new FakeZWaveStick
        {
            // Answers each SendData with its response and an OK callback that echoes its callback ID.
            RequestHandler = request => request.Function == FunctionId.SendData
                ? [FrameEncoder.Encode(FrameType.Response, FunctionId.SendData, [0x01]),
                   FrameEncoder.Encode(FrameType.Request, FunctionId.SendData, [request.Payload[^1], 0x00])]
                : null
        };
        await using var driver = await stick.StartDriverAsync();

        // Act
        for (var index = 0; index < 256; index++)
        {
            await driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        }

        // Assert
        var callbackIds = stick.ReceivedDataFrames.Select(frame => frame.Payload[^1]).ToArray();
        Assert.Equal(Enumerable.Range(1, 255).Select(id => (byte)id).Append((byte)1), callbackIds);
    }

    [Fact]
    public async Task WhenACallbackWithAnotherIdArrives_ThenItIsIgnoredAndTheMatchingCallbackCompletesTheRequest()
    {
        // Arrange
        var logger = new RecordingLogger();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync(logger: logger);

        // Act
        var send = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x07, 0x01);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x00);
        var result = await send.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.Ok, result.TransmitStatus);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Debug && entry.Message == "Received an unexpected callback of function 0x13.");
    }

    [Fact]
    public async Task WhenTheCallbackDoesNotArrive_ThenSendDataIsAbortedAfter20SecondsAndTimesOutAfter30SecondsAndTheConnectionStaysUp()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync(time);

        // Act
        var send = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        var callbackTimer = await time.WaitForTimerAsync(CallbackTimeout);
        await time.WaitForTimerAsync(AbortTimeout);
        time.Advance(AbortTimeout - TimeSpan.FromMilliseconds(1));
        var framesBeforeAbort = stick.ReceivedDataFrames.Count;
        time.Advance(TimeSpan.FromMilliseconds(1));
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        time.Advance(CallbackTimeout - AbortTimeout);
        var exception = await Record.ExceptionAsync(() => send.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.Equal(1, framesBeforeAbort);
        Assert.Equal(TimeSpan.Zero, callbackTimer.StartedAt);
        Assert.IsType<ZWaveTimeoutException>(exception);
        Assert.False(driver.Completion.IsCompleted);
        var abort = stick.ReceivedDataFrames.Single(frame => frame.Function == FunctionId.SendDataAbort);
        Assert.Equal(new byte[] { 0x01, 0x03, 0x00, 0x16, 0xEA }, FrameEncoder.Encode(abort.Type, abort.Function, abort.Payload));
    }

    [Fact]
    public async Task WhenTheCallbackArrivesAfterTheAbort_ThenItsStatusIsReturned()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync(time);

        // Act
        var send = driver.SendDataAsync(0x09, SwitchBinaryGet, 0x25, CancellationToken.None);
        await time.WaitForTimerAsync(AbortTimeout);
        time.Advance(AbortTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x02);
        var result = await send.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(ZWaveTransmitStatus.Fail, result.TransmitStatus);
    }

    [Fact]
    public async Task WhenALateCallbackArrivesAfterItsRequestTimedOut_ThenTheNextRequestIgnoresIt()
    {
        // Arrange
        var logger = new RecordingLogger();
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync(time, logger);
        var first = driver.SendDataAsync(0x09, SwitchBinaryGet, 0x25, CancellationToken.None);
        await time.WaitForTimerAsync(CallbackTimeout);
        await time.WaitForTimerAsync(AbortTimeout);
        time.Advance(AbortTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        time.Advance(CallbackTimeout - AbortTimeout);
        await Assert.ThrowsAsync<ZWaveTimeoutException>(() => first.WaitAsync(TestTimeouts.Default));

        // Act
        var second = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData) == 2);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x01);
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Message == "Received an unexpected callback of function 0x13."));
        var completedEarly = second.IsCompleted;
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x02, 0x00);
        var result = await second.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(completedEarly);
        Assert.Equal(ZWaveTransmitStatus.Ok, result.TransmitStatus);
    }

    [Fact]
    public async Task WhenTheResponseTimesOut_ThenSendDataIsAbortedAndItsCallbackIsConsumedByItsOwnRequest()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        await using var driver = await stick.StartDriverAsync(time);
        var first = driver.SendDataAsync(0x09, SwitchBinaryGet, 0x25, CancellationToken.None);
        await time.WaitForTimerAsync(ResponseTimeout);

        // Act
        time.Advance(ResponseTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x01);
        var exception = await Record.ExceptionAsync(() => first.WaitAsync(TestTimeouts.Default));
        stick.SetResponse(FunctionId.SendData, 0x01);
        var second = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData) == 2);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x02, 0x00);
        var result = await second.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.IsType<ZWaveTimeoutException>(exception);
        Assert.Equal(ZWaveTransmitStatus.Ok, result.TransmitStatus);
    }

    [Fact]
    public async Task WhenTheResponseTimesOutAndTheCallbackIsOk_ThenSendDataSucceeds()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        await using var driver = await stick.StartDriverAsync(time);
        var send = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await time.WaitForTimerAsync(ResponseTimeout);

        // Act
        time.Advance(ResponseTimeout);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x00);
        var result = await send.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(result.IsAccepted);
        Assert.Equal(ZWaveTransmitStatus.Ok, result.TransmitStatus);
    }

    [Fact]
    public async Task WhenTheCallerCancelsWhileWaitingForTheCallback_ThenSendDataIsAbortedAtOnceAndTheLineStaysInSync()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync();
        using var cancellation = new CancellationTokenSource();
        var first = driver.SendDataAsync(0x09, SwitchBinaryGet, 0x25, cancellation.Token);
        var second = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        await cancellation.CancelAsync();
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        var secondWrittenBeforeCallback = stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData) > 1;
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x02);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData) == 2);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x02, 0x00);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TestTimeouts.Default));
        Assert.False(secondWrittenBeforeCallback);
        Assert.Equal(ZWaveTransmitStatus.Ok, (await second.WaitAsync(TestTimeouts.Default)).TransmitStatus);
    }

    [Fact]
    public async Task WhenTheCallerCancelsBeforeTheResponse_ThenSendDataIsAbortedOnceTheResponseArrives()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        await using var driver = await stick.StartDriverAsync();
        using var cancellation = new CancellationTokenSource();
        var send = driver.SendDataAsync(0x09, SwitchBinaryGet, 0x25, cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        await cancellation.CancelAsync();
        stick.SendFrame(FrameType.Response, FunctionId.SendData, 0x01);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Any(frame => frame.Function == FunctionId.SendDataAbort));
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x01, 0x02);
        stick.SetResponse(FunctionId.SendData, 0x01);
        var next = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count(frame => frame.Function == FunctionId.SendData) == 2);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, 0x02, 0x00);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send.WaitAsync(TestTimeouts.Default));
        Assert.Equal(ZWaveTransmitStatus.Ok, (await next.WaitAsync(TestTimeouts.Default)).TransmitStatus);
    }

    [Fact]
    public async Task WhenTheConnectionFailsWhileWaitingForTheCallback_ThenTheRequestFaultsWithTheConnectionException()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        await using var driver = await stick.StartDriverAsync();
        var send = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        stick.Disconnect();

        // Assert
        var exception = await Record.ExceptionAsync(() => send.WaitAsync(TestTimeouts.Default));
        Assert.Same(await Record.ExceptionAsync(() => driver.Completion.WaitAsync(TestTimeouts.Default)), Assert.IsType<ZWaveConnectionException>(exception).InnerException);
    }

    [Fact]
    public async Task WhenDisposedWhileWaitingForTheCallback_ThenTheRequestFailsWithObjectDisposedAndDisposalCompletes()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.SendData, 0x01);
        var driver = await stick.StartDriverAsync(time);
        var send = driver.SendDataAsync(0x14, SwitchBinaryGet, 0x25, CancellationToken.None);
        await time.WaitForTimerAsync(CallbackTimeout);

        // Act
        await driver.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAsync<ObjectDisposedException>(() => send.WaitAsync(TestTimeouts.Default));
        Assert.True(stick.IsDisposed);
    }

    [Fact]
    public async Task WhenTheCommandDoesNotFitIntoAFrame_ThenSendDataThrowsWithoutWriting()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        await using var driver = await stick.StartDriverAsync();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => driver.SendDataAsync(0x14, new byte[249], 0x25, CancellationToken.None).WaitAsync(TestTimeouts.Default));
        Assert.Empty(stick.ReceivedDataFrames);
    }
}
