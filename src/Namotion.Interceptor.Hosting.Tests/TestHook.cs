using Namotion.Interceptor.Hosting.Tests.Models;
using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Hosting.Tests;

/// <summary>
/// A production seam, armed to report when the code under test reaches it and to hold there until the
/// test lets it past.
/// </summary>
/// <remarks>
/// Disposal disarms the seam and releases whatever is parked on it, so an assertion that fails while a
/// transition is held leaves no queue wedged on a hook nothing is going to release. That is why the arming
/// helpers on <see cref="TestHookExtensions"/> are meant to be held in a <c>using</c>.
/// </remarks>
internal sealed class TestHook : IDisposable
{
    private readonly Action _disarm;
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _reported;

    private TestHook(Action disarm) => _disarm = disarm;

    /// <summary>
    /// Runs inside the seam before it reports being reached, so whatever it does is in place by the time
    /// a test thread waiting for the seam returns. Runs for the first entry only: releasing the hook is
    /// permanent, so every later pass through the seam would otherwise repeat the side effect.
    /// </summary>
    public Action? OnReached { get; set; }

    /// <summary>Completes once the code under test has reached the seam.</summary>
    public Task Reached => _reached.Task;

    /// <summary>Whether the seam has been reached, read without waiting for it.</summary>
    public bool WasReached => _reached.Task.IsCompleted;

    /// <summary>Lets what is held at the seam past it, and everything that reaches it afterwards.</summary>
    public void Release() => _released.TrySetResult();

    public Task WaitUntilReachedAsync() => _reached.Task.WaitAsync(TestTimeouts.Default);

    /// <summary>
    /// Waits for the seam from a thread that cannot await, such as another seam's body. Throws on the
    /// timeout rather than returning, symmetrically with the awaitable form: a seam that is never reached
    /// otherwise lets the test carry on and assert against a state nothing produced.
    /// </summary>
    public void WaitUntilReached()
    {
        if (!_reached.Task.Wait(TestTimeouts.Default))
        {
            throw new TimeoutException($"The seam was not reached within {TestTimeouts.Default.TotalSeconds:0} seconds.");
        }
    }

    public void Dispose()
    {
        _disarm();
        Release();
    }

    /// <summary>Arms a seam whose body is awaited, so holding it parks rather than blocking a thread.</summary>
    public static TestHook Arm(Action<Func<Task>?> seam)
    {
        var hook = new TestHook(() => seam(null));
        seam(hook.EnterAsync);
        return hook;
    }

    /// <summary>Arms a seam whose body is synchronous, so holding it blocks the thread that reached it.</summary>
    public static TestHook ArmBlocking(Action<Action?> seam)
    {
        var hook = new TestHook(() => seam(null));
        seam(hook.EnterAndBlock);
        return hook;
    }

    private Task EnterAsync()
    {
        ReportReached();
        return _released.Task;
    }

    private void EnterAndBlock()
    {
        ReportReached();
        _released.Task.Wait(TestTimeouts.Default);
    }

    /// <summary>
    /// Reports the first entry and nothing after it. The completion is set inside the same guard, so a
    /// waiter never returns before <see cref="OnReached"/> has finished.
    /// </summary>
    private void ReportReached()
    {
        if (Interlocked.Exchange(ref _reported, 1) == 0)
        {
            OnReached?.Invoke();
            _reached.TrySetResult();
        }
    }
}
