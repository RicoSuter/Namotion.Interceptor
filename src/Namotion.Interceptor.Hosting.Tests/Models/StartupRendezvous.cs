using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// Completes once the expected number of starts have arrived, and releases all of them together.
/// </summary>
public sealed class StartupRendezvous
{
    private readonly TaskCompletionSource _allArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly int _expected;

    private int _arrived;

    public StartupRendezvous(int expected)
    {
        _expected = expected;
    }

    /// <summary>Reports one arrival and waits for the rest, without occupying a thread.</summary>
    public Task ArriveAndWaitAsync()
    {
        if (Interlocked.Increment(ref _arrived) == _expected)
        {
            _allArrived.TrySetResult();
        }

        return _allArrived.Task;
    }

    public async Task WaitForAllAsync(TimeSpan timeout)
    {
        try
        {
            await _allArrived.Task.WaitAsync(timeout);
        }
        catch (TimeoutException)
        {
            throw new TimeoutException(
                $"Only {Volatile.Read(ref _arrived)} of {_expected} starts were running at once. " +
                "Starts that overlap all arrive; starts that run in series never reach the second, " +
                "because the first is still waiting here.");
        }
    }
}
