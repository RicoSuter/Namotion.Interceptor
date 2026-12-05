using Namotion.Interceptor.Testing;
using Namotion.ZWave.Network;
using Namotion.ZWave.Tests.Testing;

namespace Namotion.ZWave.Tests.Network;

/// <summary>What the loop of an operation waits for, and its limits.</summary>
public class NetworkOperationInputsTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly TimerRecordingTimeProvider _time = new();
    private readonly NetworkOperationInputs _inputs;

    public NetworkOperationInputsTests()
    {
        _inputs = new NetworkOperationInputs(_time);
    }

    [Fact]
    public async Task WhenInputsArePosted_ThenTheyAreReadInTheirOrderAlsoAfterTheDeadline()
    {
        // Arrange
        var deadline = StartDeadline();
        _inputs.Post(new StopRequestedInput());
        _inputs.Post(new StartCanceledInput());
        _time.Advance(Limit);

        // Act
        var first = await _inputs.ReadAsync(deadline, CancellationToken.None).WaitAsync(TestTimeouts.Default, CancellationToken.None);
        var second = await _inputs.ReadAsync(deadline, CancellationToken.None).WaitAsync(TestTimeouts.Default, CancellationToken.None);
        var third = await _inputs.ReadAsync(deadline, CancellationToken.None).WaitAsync(TestTimeouts.Default, CancellationToken.None);

        // Assert
        Assert.IsType<StopRequestedInput>(first);
        Assert.IsType<StartCanceledInput>(second);
        Assert.Null(third);
        Assert.Equal(TimeSpan.Zero, deadline.GetRemaining(_time));
    }

    [Fact]
    public async Task WhenTheDeadlinePassesWhileTheLoopWaits_ThenTheReadReturnsNull()
    {
        // Arrange
        var read = _inputs.ReadAsync(StartDeadline(), CancellationToken.None);
        await _time.WaitForTimerAsync(Limit);

        // Act
        _time.Advance(Limit);

        // Assert
        Assert.Null(await read.WaitAsync(TestTimeouts.Default, CancellationToken.None));
    }

    [Fact]
    public async Task WhenTheReadIsCanceled_ThenItThrowsAlsoWithAnInputLeft()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var read = _inputs.ReadAsync(deadline: null, cancellation.Token);

        // Act
        await cancellation.CancelAsync();
        _inputs.Post(new StopRequestedInput());

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read.WaitAsync(TestTimeouts.Default, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _inputs.ReadAsync(deadline: null, cancellation.Token).WaitAsync(TestTimeouts.Default, CancellationToken.None));
    }

    private OperationDeadline StartDeadline() => new(_time.GetTimestamp(), Limit, _time.GetUtcNow() + Limit);
}
