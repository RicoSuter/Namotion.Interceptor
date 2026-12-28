using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Tests.Models;

public sealed class TrackedBackgroundService : IHostedService, IAsyncDisposable
{
    private int _disposeCount;
    private int _startCount;

    public bool ThrowOnStart { get; init; }

    /// <summary>Throws from <see cref="StopAsync"/>, after the stop has run.</summary>
    public Exception? StopFailure { get; init; }

    /// <summary>
    /// Throws from <see cref="DisposeAsync"/>. The handler disposes from a transition body, on the
    /// stop path and on the cleanup after a failed start, and only the second of those is a path where
    /// an escape is observable: it skips the rethrow that hands the caller the start's own exception.
    /// </summary>
    public bool ThrowOnDispose { get; init; }

    public bool IsStarted { get; private set; }

    /// <summary>Calls into <see cref="StartAsync"/>, so a start on a disposed instance is measurable.</summary>
    public int StartCount => Volatile.Read(ref _startCount);

    public bool IsStopped { get; private set; }

    /// <summary>Awaited inside <see cref="StartAsync"/>, before the instance reports itself started.</summary>
    public Func<Task>? StartHold { get; init; }

    /// <summary>
    /// Awaited inside <see cref="StopAsync"/>. Lets a test hold the instance mid stop and read what the
    /// attachment reports while it is still being torn down.
    /// </summary>
    public Func<Task>? StopHold { get; set; }

    public bool IsDisposed => Volatile.Read(ref _disposeCount) > 0;

    public int DisposeCount => Volatile.Read(ref _disposeCount);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _startCount);

        if (StartHold is { } hold)
        {
            await hold();
        }

        if (ThrowOnStart)
        {
            throw new InvalidOperationException("start failed");
        }

        IsStarted = true;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Honors the token like any real hosted service, which is what makes a canceled stop
        // observable: the handler still has to dispose an instance whose stop was cut short.
        cancellationToken.ThrowIfCancellationRequested();

        if (StopHold is { } hold)
        {
            await hold();
        }

        IsStopped = true;

        if (StopFailure is { } stopFailure)
        {
            throw stopFailure;
        }
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _disposeCount);

        if (ThrowOnDispose)
        {
            throw new InvalidOperationException("dispose failed");
        }

        return ValueTask.CompletedTask;
    }
}
