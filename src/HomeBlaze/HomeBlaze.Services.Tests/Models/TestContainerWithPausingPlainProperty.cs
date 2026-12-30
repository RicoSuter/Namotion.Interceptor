using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Services.Tests.Models;

/// <summary>
/// Test model with a property that is not intercepted, whose next read can pause after it read its value, so that a test
/// can change the graph while a resolution is in progress.
/// </summary>
[InterceptorSubject]
public partial class TestContainerWithPausingPlainProperty
{
    private TestContainer? _plain;
    private TaskCompletionSource? _read;
    private Task? _resume;

    public TestContainer? Plain
    {
        get
        {
            var value = _plain;
            if (Interlocked.Exchange(ref _read, null) is { } read)
            {
                read.SetResult();
                _resume!.Wait();
            }

            return value;
        }
        set => _plain = value;
    }

    /// <summary>Makes the next read of <see cref="Plain"/> complete <paramref name="read"/> after it read the value, then wait for <paramref name="resume"/>.</summary>
    public void PauseNextRead(TaskCompletionSource read, Task resume)
    {
        _resume = resume;
        Volatile.Write(ref _read, read);
    }
}
