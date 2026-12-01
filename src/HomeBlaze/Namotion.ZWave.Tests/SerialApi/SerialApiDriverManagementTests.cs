using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;

namespace Namotion.ZWave.Tests.SerialApi;

/// <summary>The requests of network management: without a response, with a claim, and with their own callback rules.</summary>
public class SerialApiDriverManagementTests
{
    private static readonly TimeSpan AcknowledgementTimeout = TimeSpan.FromMilliseconds(1600);
    private static readonly TimeSpan FirstRetransmissionDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan SecondRetransmissionDelay = TimeSpan.FromMilliseconds(1100);
    private static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RemovalTimeout = TimeSpan.FromSeconds(125);

    [Fact]
    public async Task WhenARequestHasNoResponse_ThenItsAckCompletesItAndTheNextRequestIsWritten()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.GetControllerId, 0x22);
        await using var driver = await stick.StartDriverAsync(time);

        // Act
        await driver.SendWithoutResponseAsync(FunctionId.AddNodeToNetwork, new byte[] { 0xC5, 0x00 }, claim: null, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        await driver.SendRequestAsync(FunctionId.GetControllerId, default, CancellationToken.None).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0xC5, 0x00 }, stick.ReceivedDataFrames[0].Payload);
        Assert.Equal(TimeSpan.Zero, time.Elapsed);
    }

    [Fact]
    public async Task WhenARequestWithoutAResponseIsRejectedThreeTimes_ThenItFailsAndTheConnectionStaysUp()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgementHandler = _ => FakeAcknowledgement.Nak };
        await using var driver = await stick.StartDriverAsync(time);

        // Act
        var request = driver.SendWithoutResponseAsync(FunctionId.AddNodeToNetwork, new byte[] { 0xC5, 0x00 }, claim: null, CancellationToken.None);
        await AdvanceThroughRetransmissionsAsync(time);

        // Assert
        await Assert.ThrowsAsync<ZWaveControllerException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.Equal(3, stick.ReceivedDataFrames.Count);
        Assert.False(driver.Completion.IsCompleted);
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork)]
    [InlineData(FunctionId.RemoveNodeFromNetwork)]
    public async Task WhenACallbackArrivesBeforeTheAckOfItsStart_ThenItIsAcknowledgedAndDelivered(byte function)
    {
        // Arrange
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync();
        var request = driver.SendWithoutResponseAsync(function, new byte[] { 0xC1, 0x42 }, claim: null, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act
        stick.SendFrame(FrameType.Request, function, 0x42, 0x01);
        var callback = await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);
        var isCompletedByTheCallback = request.IsCompleted;
        stick.SendToHost(FrameHeader.Ack);
        await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0x42, 0x01 }, callback.Payload);
        Assert.False(isCompletedByTheCallback);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedAckCount == 1);
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork, 1, false)]
    [InlineData(FunctionId.RemoveNodeFromNetwork, 1, true)]
    [InlineData(FunctionId.AddNodeToNetwork, 3, false)]
    public async Task WhenTheCallbackOfAStartArrivesWithoutAnyAck_ThenTheStartSucceedsWithoutAnotherWrite(byte function, int writes, bool isInDelay)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync(time);
        var request = driver.SendWithoutResponseAsync(function, new byte[] { 0xC1, 0x42 }, claim: null, CancellationToken.None);
        if (isInDelay)
        {
            await PassAsync(time, AcknowledgementTimeout);
            await time.WaitForTimerAsync(FirstRetransmissionDelay);
        }
        else if (writes == 3)
        {
            await PassAsync(time, AcknowledgementTimeout);
            await PassAsync(time, FirstRetransmissionDelay);
            await PassAsync(time, AcknowledgementTimeout, occurrence: 2);
            await PassAsync(time, SecondRetransmissionDelay);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == writes);

        // Act
        stick.SendFrame(FrameType.Request, function, 0x42, 0x01);
        await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);
        var isCompletedByTheCallback = request.IsCompleted;
        await (isInDelay ? PassAsync(time, FirstRetransmissionDelay) : PassAsync(time, AcknowledgementTimeout, occurrence: writes));
        await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isCompletedByTheCallback);
        Assert.Equal(writes, stick.ReceivedDataFrames.Count);
        Assert.False(driver.Completion.IsCompleted);
    }

    [Fact]
    public async Task WhenAStartIsRejectedAfterItsCallbackArrived_ThenItSucceedsWithoutAnotherWrite()
    {
        // Arrange
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync();
        var request = driver.SendWithoutResponseAsync(FunctionId.AddNodeToNetwork, new byte[] { 0xC1, 0x42 }, claim: null, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);

        // Act: the CAN can only answer an earlier frame.
        stick.SendFrame(FrameType.Request, FunctionId.AddNodeToNetwork, 0x42, 0x01);
        stick.SendToHost(FrameHeader.Can);
        await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Single(stick.ReceivedDataFrames);
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork, 0x42, FunctionId.AddNodeToNetwork, 0x43)]
    [InlineData(FunctionId.AddNodeToNetwork, 0x42, FunctionId.RemoveNodeFromNetwork, 0x42)]
    [InlineData(FunctionId.AddNodeToNetwork, 0x00, FunctionId.AddNodeToNetwork, 0x00)]
    public async Task WhenACallbackIsNotTheOneOfTheRequest_ThenTheRequestIsWrittenAgainWithoutItsAck(byte function, byte callbackId, byte otherFunction, byte otherCallbackId)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync(time);
        var request = driver.SendWithoutResponseAsync(function, new byte[] { 0xC1, callbackId }, claim: null, CancellationToken.None);
        await time.WaitForTimerAsync(AcknowledgementTimeout);

        // Act
        stick.SendFrame(FrameType.Request, otherFunction, otherCallbackId, 0x01);
        await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);
        time.Advance(AcknowledgementTimeout);
        await PassAsync(time, FirstRetransmissionDelay);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 2);
        stick.SendToHost(FrameHeader.Ack);

        // Assert
        await request.WaitAsync(TestTimeouts.Default);
    }

    [Theory]
    [InlineData(FunctionId.AddNodeToNetwork, FrameHeader.Ack)]
    [InlineData(FunctionId.GetControllerId, FrameHeader.Ack)]
    [InlineData(FunctionId.GetControllerId, FrameHeader.Nak)]
    [InlineData(FunctionId.GetControllerId, FrameHeader.Can)]
    [InlineData(FunctionId.SendData, FrameHeader.Ack)]
    public async Task WhenAnEarlierWriteIsNotAnsweredYet_ThenAStopWaitsForTheAnswerWhichDoesNotConfirmIt(byte function, byte lateAnswer)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync(time);
        await CompleteWithOneAnswerMissingAsync(driver, stick, time, function);

        // Act
        var stop = SendStopAsync(driver);
        await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 3);
        var framesBeforeTheAnswer = stick.ReceivedDataFrames.Count;
        stick.SendToHost(lateAnswer);
        await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 4);
        var framesAfterTheAnswer = stick.ReceivedDataFrames.Count;
        var delays = time.Timers.Count(timer => timer.DueTime == FirstRetransmissionDelay);
        stick.SendToHost(FrameHeader.Can);
        await PassAsync(time, FirstRetransmissionDelay, delays + 1);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 4);
        var isConfirmed = stop.IsCompleted;
        stick.SendToHost(FrameHeader.Ack);
        await stop.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, framesBeforeTheAnswer);
        Assert.Equal(3, framesAfterTheAnswer);
        Assert.False(isConfirmed);
    }

    [Theory]
    [InlineData(FrameHeader.Nak)]
    [InlineData(FrameHeader.Can)]
    public async Task WhenAnEarlierWriteIsNotAnsweredYet_ThenRemoveFailedNodeWaitsForTheAnswerAndIsWrittenOnce(byte lateAnswer)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync(time);
        await CompleteWithOneAnswerMissingAsync(driver, stick, time, FunctionId.GetControllerId);
        var claim = new RequestClaim();

        // Act: the late answer would end the first write, although the controller takes it and then refuses a second one.
        var removal = SendRemovalAsync(driver, claim);
        await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 3);
        var framesBeforeTheAnswer = stick.ReceivedDataFrames.Count;
        var isTakenBeforeTheAnswer = claim.IsTaken;
        stick.SendToHost(lateAnswer);
        await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 4);
        stick.SendToHost(FrameHeader.Ack);
        stick.SendFrame(FrameType.Response, FunctionId.RemoveFailedNode, 0x00);
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x42, 0x01);
        var callback = await removal.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(2, framesBeforeTheAnswer);
        Assert.False(isTakenBeforeTheAnswer);
        Assert.Equal(new byte[] { 0x42, 0x01 }, callback.Payload);
        Assert.Equal(3, stick.ReceivedDataFrames.Count);
    }

    [Fact]
    public async Task WhenAnEarlierWriteIsNeverAnswered_ThenOnlyTheNextStopWaitsForTheAcknowledgementTimeout()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        stick.SetResponse(FunctionId.GetControllerVersion, 0x00);
        await using var driver = await stick.StartDriverAsync(time);
        await CompleteWithOneAnswerMissingAsync(driver, stick, time, FunctionId.AddNodeToNetwork);
        stick.AcknowledgesFrames = true;
        var elapsed = time.Elapsed;

        // Act
        await driver.SendRequestAsync(FunctionId.GetControllerVersion, default, CancellationToken.None).WaitAsync(TestTimeouts.Default);
        var timers = time.Timers.Count(timer => timer.DueTime == AcknowledgementTimeout);
        var stop = SendStopAsync(driver);
        await time.WaitForTimerAsync(AcknowledgementTimeout, timers + 1);
        var framesBeforeTheTimeout = stick.ReceivedDataFrames.Count;
        time.Advance(AcknowledgementTimeout);
        await stop.WaitAsync(TestTimeouts.Default);
        await SendStopAsync(driver).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(3, framesBeforeTheTimeout);
        Assert.Equal(5, stick.ReceivedDataFrames.Count);
        Assert.Equal(AcknowledgementTimeout, time.Elapsed - elapsed);
    }

    [Theory]
    [InlineData("claim", typeof(OperationCanceledException))]
    [InlineData("failure", typeof(ZWaveConnectionException))]
    [InlineData("disposal", typeof(ObjectDisposedException))]
    public async Task WhenAStartWaitsForAnEarlierAnswer_ThenItCanStillBeCanceledAndEndsAtOnceWithTheDriver(string end, Type exceptionType)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync(time);
        await CompleteWithOneAnswerMissingAsync(driver, stick, time, FunctionId.AddNodeToNetwork);
        var claim = new RequestClaim();
        var start = driver.SendWithoutResponseAsync(FunctionId.AddNodeToNetwork, new byte[] { 0xC1, 0x42 }, claim, CancellationToken.None);
        await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 3);

        // Act
        switch (end)
        {
            case "claim":
                Assert.True(claim.TryCancel());
                stick.SendToHost(FrameHeader.Ack);
                break;
            case "failure":
                stick.Disconnect();
                break;
            default:
                await driver.DisposeAsync().AsTask().WaitAsync(TestTimeouts.Default);
                break;
        }

        var exception = await Record.ExceptionAsync(() => start.WaitAsync(TestTimeouts.Default));

        // Assert
        Assert.IsType(exceptionType, exception);
        Assert.False(claim.IsTaken);
        Assert.Equal(2, stick.ReceivedDataFrames.Count);
    }

    [Fact]
    public async Task WhenAQueuedRequestIsCanceledThroughItsClaim_ThenItIsNeverWritten()
    {
        // Arrange
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync();
        var first = driver.SendWithoutResponseAsync(FunctionId.RemoveNodeFromNetwork, new byte[] { 0xC5, 0x00 }, claim: null, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);
        var claim = new RequestClaim();
        var request = driver.SendWithoutResponseAsync(FunctionId.AddNodeToNetwork, new byte[] { 0xC1, 0x42 }, claim, CancellationToken.None);

        // Act
        var isCanceled = claim.TryCancel();
        stick.SendToHost(FrameHeader.Ack);
        await first.WaitAsync(TestTimeouts.Default);

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.True(isCanceled);
        Assert.False(claim.IsTaken);
        Assert.Single(stick.ReceivedDataFrames);
    }

    [Fact]
    public async Task WhenTheDriverTookARequest_ThenItsClaimCanNoLongerCancelItAlsoWhenItsAckIsMissing()
    {
        // Arrange
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync();
        var claim = new RequestClaim();

        // Act
        var request = driver.SendWithoutResponseAsync(FunctionId.AddNodeToNetwork, new byte[] { 0xC1, 0x42 }, claim, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);
        var isCanceled = claim.TryCancel();
        stick.Disconnect();

        // Assert
        await Assert.ThrowsAsync<ZWaveConnectionException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.False(isCanceled);
        Assert.True(claim.IsTaken);
    }

    [Fact]
    public async Task WhenTheClaimAndTheSendLoopRace_ThenExactlyOneOfThemWins()
    {
        for (var round = 0; round < 200; round++)
        {
            // Arrange
            var claim = new RequestClaim();
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            // Act
            var take = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => start.Task.Wait(TestTimeouts.Default) && claim.TryTake(round));
            var cancel = DedicatedThreadTestHelpers.RunOnDedicatedThreadAsync(() => start.Task.Wait(TestTimeouts.Default) && claim.TryCancel());
            start.SetResult();
            var isTaken = await take.WaitAsync(TestTimeouts.Default);
            var isCanceled = await cancel.WaitAsync(TestTimeouts.Default);

            // Assert
            Assert.NotEqual(isTaken, isCanceled);
            Assert.Equal(isTaken, claim.IsTaken);
            Assert.Equal(isTaken ? round : null, claim.TakenAt);
        }
    }

    [Fact]
    public async Task WhenRemoveFailedNodeIsAnsweredWithZero_ThenItIsAcceptedAndItsCallbackIsReturned()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.RemoveFailedNode, 0x00);
        await using var driver = await stick.StartDriverAsync();
        var claim = new RequestClaim();

        // Act
        var request = SendRemovalAsync(driver, claim);
        var isAccepted = await claim.Accepted.WaitAsync(TestTimeouts.Default);
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x43, 0x01);
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x42, 0x02);
        var callback = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.True(isAccepted);
        Assert.Equal(new byte[] { 0x09, 0x42 }, stick.ReceivedDataFrames[0].Payload);
        Assert.Equal(FrameType.Request, callback.Type);
        Assert.Equal(new byte[] { 0x42, 0x02 }, callback.Payload);
    }

    [Fact]
    public async Task WhenRemoveFailedNodeIsRefused_ThenItsResponseIsReturnedWithoutWaiting()
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.RemoveFailedNode, 0x08);
        await using var driver = await stick.StartDriverAsync();
        var claim = new RequestClaim();

        // Act
        var response = await SendRemovalAsync(driver, claim).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(FrameType.Response, response.Type);
        Assert.Equal(new byte[] { 0x08 }, response.Payload);
        Assert.False(claim.Accepted.IsCompleted);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(3, false)]
    public async Task WhenTheCallbackOfRemoveFailedNodeArrivesWithoutAnyAck_ThenItIsReturnedWithoutAnotherWrite(int writes, bool isInDelay)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgesFrames = false };
        await using var driver = await stick.StartDriverAsync(time);
        var claim = new RequestClaim();
        var request = SendRemovalAsync(driver, claim);
        if (writes == 3)
        {
            await PassAsync(time, AcknowledgementTimeout);
            await PassAsync(time, FirstRetransmissionDelay);
            await PassAsync(time, AcknowledgementTimeout, occurrence: 2);
            await PassAsync(time, SecondRetransmissionDelay);
        }

        await time.WaitForTimerAsync(AcknowledgementTimeout, writes);
        if (isInDelay)
        {
            time.Advance(AcknowledgementTimeout);
            await time.WaitForTimerAsync(FirstRetransmissionDelay);
        }

        // Act: the driver handled the callback once it delivers the frame after it.
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x42, 0x02);
        stick.SendFrame(FrameType.Request, FunctionId.ApplicationUpdate, 0x10);
        await driver.UnsolicitedFrames.ReadAsync().AsTask().WaitAsync(TestTimeouts.Default);
        time.Advance(isInDelay ? FirstRetransmissionDelay : AcknowledgementTimeout);
        await PassAsync(time, new ZWaveControllerOptions().ResponseTimeout);
        var callback = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0x42, 0x02 }, callback.Payload);
        Assert.False(await claim.Accepted.WaitAsync(TestTimeouts.Default));
        Assert.Equal(writes, stick.ReceivedDataFrames.Count);
        Assert.False(driver.Completion.IsCompleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenRemoveFailedNodeIsRefusedAfterAnEarlierWriteTimedOut_ThenItsCallbackIsStillAwaited(bool isRejectedInBetween)
    {
        // Arrange: the controller executes the first write, whose ACK is lost, and refuses the last one, as it is busy.
        var time = new TimerRecordingTimeProvider();
        var acknowledgements = new Queue<FakeAcknowledgement>(isRejectedInBetween
            ? [FakeAcknowledgement.Lost, FakeAcknowledgement.Nak, FakeAcknowledgement.Ack]
            : [FakeAcknowledgement.Lost, FakeAcknowledgement.Ack]);
        var stick = new FakeZWaveStick { AcknowledgementHandler = _ => acknowledgements.Dequeue() };
        stick.SetResponse(FunctionId.RemoveFailedNode, 0x00);
        await using var driver = await stick.StartDriverAsync(time);
        var claim = new RequestClaim();

        // Act
        var request = SendRemovalAsync(driver, claim);
        await PassAsync(time, AcknowledgementTimeout);
        stick.SetResponse(FunctionId.RemoveFailedNode, 0x10);
        await PassAsync(time, FirstRetransmissionDelay);
        if (isRejectedInBetween)
        {
            await PassAsync(time, SecondRetransmissionDelay);
        }

        var isAccepted = await claim.Accepted.WaitAsync(TestTimeouts.Default);
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x42, 0x01);
        var callback = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isAccepted);
        Assert.Equal(FrameType.Request, callback.Type);
        Assert.Equal(new byte[] { 0x42, 0x01 }, callback.Payload);
        Assert.Empty(acknowledgements);
    }

    [Theory]
    [InlineData(FrameHeader.Nak)]
    [InlineData(FrameHeader.Can)]
    public async Task WhenRemoveFailedNodeIsRefusedAfterARejectedWrite_ThenItsResponseIsReturnedWithoutWaiting(byte rejection)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        stick.EnqueueAcknowledgement(rejection);
        stick.SetResponse(FunctionId.RemoveFailedNode, 0x10);
        await using var driver = await stick.StartDriverAsync(time);
        var claim = new RequestClaim();

        // Act
        var request = SendRemovalAsync(driver, claim);
        await PassAsync(time, FirstRetransmissionDelay);
        var response = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(new byte[] { 0x10 }, response.Payload);
        Assert.Equal(FirstRetransmissionDelay, time.Elapsed);
        Assert.False(claim.Accepted.IsCompleted);
    }

    [Fact]
    public async Task WhenTheResponseOfRemoveFailedNodeIsMissing_ThenItsCallbackIsStillAwaited()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick();
        await using var driver = await stick.StartDriverAsync(time);
        var claim = new RequestClaim();

        // Act
        var request = SendRemovalAsync(driver, claim);
        await time.WaitForTimerAsync(ResponseTimeout);
        time.Advance(ResponseTimeout);
        var isAccepted = await claim.Accepted.WaitAsync(TestTimeouts.Default);
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x42, 0x01);
        var callback = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isAccepted);
        Assert.Equal(new byte[] { 0x42, 0x01 }, callback.Payload);
    }

    [Fact]
    public async Task WhenTheAckOfRemoveFailedNodeIsMissing_ThenItsCallbackIsStillAwaited()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var stick = new FakeZWaveStick { AcknowledgementHandler = _ => FakeAcknowledgement.Nak };
        await using var driver = await stick.StartDriverAsync(time);
        var claim = new RequestClaim();

        // Act
        var request = SendRemovalAsync(driver, claim);
        await AdvanceThroughRetransmissionsAsync(time);
        var isAccepted = await claim.Accepted.WaitAsync(TestTimeouts.Default);
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x42, 0x01);
        var callback = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isAccepted);
        Assert.Equal(new byte[] { 0x42, 0x01 }, callback.Payload);
        Assert.Equal(3, stick.ReceivedDataFrames.Count);
    }

    [Fact]
    public async Task WhenTheCallbackOfRemoveFailedNodeIsMissing_ThenItTimesOutAfterItsOwnLimitAndALateOneIsIgnored()
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var logger = new RecordingLogger();
        var stick = new FakeZWaveStick();
        stick.SetResponse(FunctionId.RemoveFailedNode, 0x00);
        await using var driver = await stick.StartDriverAsync(time, logger);

        // Act
        var request = SendRemovalAsync(driver, new RequestClaim());
        await time.WaitForTimerAsync(RemovalTimeout);
        time.Advance(RemovalTimeout);
        var exception = await Assert.ThrowsAsync<ZWaveTimeoutException>(() => request.WaitAsync(TestTimeouts.Default));
        stick.SendFrame(FrameType.Request, FunctionId.RemoveFailedNode, 0x42, 0x01);

        // Assert
        Assert.Contains("125 s", exception.Message, StringComparison.Ordinal);
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Entries.Any(entry => entry.Level == LogLevel.Debug && entry.Message == "Received an unexpected callback of function 0x61."));
    }

    [Theory]
    [InlineData(FunctionId.DeleteSucReturnRoute, FunctionId.DeleteSucReturnRoute)]
    [InlineData(FunctionId.DeleteSucReturnRoute, FunctionId.AssignSucReturnRoute)]
    [InlineData(FunctionId.AssignSucReturnRoute, FunctionId.DeleteSucReturnRoute)]
    public async Task WhenTheCallbackOfAReturnRouteHasTheCurrentId_ThenEitherFunctionAnswersIt(byte function, byte callbackFunction)
    {
        // Arrange
        var stick = new FakeZWaveStick();
        stick.SetResponse(function, 0x01);
        await using var driver = await stick.StartDriverAsync();
        var request = driver.SendCallbackRequestAsync(function, new byte[] { 24 }, SerialApiCallback.SucReturnRoute, immediate: false, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => stick.ReceivedDataFrames.Count == 1);
        var callbackId = stick.ReceivedDataFrames[0].Payload[1];

        // Act: neither another ID nor another function answers it.
        stick.SendFrame(FrameType.Request, callbackFunction, (byte)(callbackId + 1), 0x00);
        stick.SendFrame(FrameType.Request, FunctionId.SendData, callbackId, 0x00);
        stick.SendFrame(FrameType.Request, callbackFunction, callbackId, 0x01);
        var callback = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.Equal(callbackFunction, callback!.Value.Function);
        Assert.Equal(new byte[] { callbackId, 0x01 }, callback.Value.Payload);
    }

    private static Task SendStopAsync(SerialApiDriver driver) =>
        driver.SendWithoutResponseAsync(FunctionId.RemoveNodeFromNetwork, new byte[] { 0xC5, 0x00 }, claim: null, CancellationToken.None);

    // Completes a first request with two writes, of which only one was answered: its frame was written twice, as its ACK
    // was late, or SendDataAbort got no ACK. Both wait for their ACK, so both start a timer.
    private static async Task CompleteWithOneAnswerMissingAsync(SerialApiDriver driver, FakeZWaveStick stick, TimerRecordingTimeProvider time, byte function)
    {
        Task request;
        if (function == FunctionId.SendData)
        {
            var abortTimeout = new ZWaveControllerOptions().SendDataAbortTimeout;
            request = driver.SendCallbackRequestAsync(function, new byte[] { 20, 1, 0x00, 0x25 }, SerialApiCallback.SendData, immediate: false, CancellationToken.None);
            await time.WaitForTimerAsync(AcknowledgementTimeout);
            stick.SendToHost(FrameHeader.Ack);
            stick.SendFrame(FrameType.Response, function, 0x01);
            await PassAsync(time, abortTimeout);
            await PassAsync(time, AcknowledgementTimeout, occurrence: 2);
            stick.SendFrame(FrameType.Request, function, stick.ReceivedDataFrames[0].Payload[^1], 0x00);
        }
        else
        {
            request = function == FunctionId.GetControllerId
                ? driver.SendRequestAsync(function, default, CancellationToken.None)
                : driver.SendWithoutResponseAsync(function, new byte[] { 0xC5, 0x00 }, claim: null, CancellationToken.None);
            await PassAsync(time, AcknowledgementTimeout);
            await PassAsync(time, FirstRetransmissionDelay);
            await time.WaitForTimerAsync(AcknowledgementTimeout, occurrence: 2);
            stick.SendToHost(FrameHeader.Ack);
            stick.SendFrame(FrameType.Response, FunctionId.GetControllerId, 0x22);
        }

        await request.WaitAsync(TestTimeouts.Default);
    }

    private static Task<DataFrame> SendRemovalAsync(SerialApiDriver driver, RequestClaim claim) =>
        driver.SendClaimedRequestAsync(FunctionId.RemoveFailedNode, new byte[] { 0x09, 0x42 }, SerialApiCallback.FailedNodeRemoval(0x42, RemovalTimeout), claim);

    // The delays after the first two failed attempts.
    private static async Task AdvanceThroughRetransmissionsAsync(TimerRecordingTimeProvider time)
    {
        await PassAsync(time, FirstRetransmissionDelay);
        await PassAsync(time, SecondRetransmissionDelay);
    }

    private static async Task PassAsync(TimerRecordingTimeProvider time, TimeSpan limit, int occurrence = 1)
    {
        await time.WaitForTimerAsync(limit, occurrence);
        time.Advance(limit);
    }
}
