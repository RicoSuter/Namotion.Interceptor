using Namotion.Interceptor.Testing;
using Namotion.ZWave.SerialApi;
using Namotion.ZWave.Tests.Testing;

namespace Namotion.ZWave.Tests.SerialApi;

public class UnansweredFramesTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhenAnAnswerArrivesThatNoFrameWaitsFor_ThenItDoesNotCountForALaterFrame(bool isAfterATimeout)
    {
        // Arrange
        var time = new TimerRecordingTimeProvider();
        var frames = new UnansweredFrames();
        if (isAfterATimeout)
        {
            frames.Add();
            var first = frames.WaitAsync(Timeout, time, CancellationToken.None);
            time.Advance(Timeout);
            await first.WaitAsync(TestTimeouts.Default);
        }

        // Act
        frames.TakeAnswer();
        frames.Add();
        var wait = frames.WaitAsync(Timeout, time, CancellationToken.None);
        var isAnsweredByTheEarlierAnswer = wait.IsCompleted;
        frames.TakeAnswer();
        await wait.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(isAnsweredByTheEarlierAnswer);
    }
}
