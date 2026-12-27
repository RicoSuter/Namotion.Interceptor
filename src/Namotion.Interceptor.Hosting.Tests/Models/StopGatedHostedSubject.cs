using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A subject that is its own <see cref="BackgroundService"/> and whose <see cref="StopAsync"/> holds
/// until <see cref="StopGate"/> completes, so a test can observe what is waiting on that stop.
/// </summary>
[InterceptorSubject]
public partial class StopGatedHostedSubject : BackgroundService
{
    private int _startCount;
    private int _stopCount;
    private bool _stopReturned;

    public partial string? Name { get; set; }

    /// <summary>Awaited inside <see cref="StopAsync"/> before the base stop runs.</summary>
    public TaskCompletionSource StopGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>How many <see cref="StartAsync"/> calls have returned.</summary>
    public int StartCount => Volatile.Read(ref _startCount);

    /// <summary>How often <see cref="StopAsync"/> was entered.</summary>
    public int StopCount => Volatile.Read(ref _stopCount);

    /// <summary>Whether a <see cref="StopAsync"/> call has returned.</summary>
    public bool StopReturned => Volatile.Read(ref _stopReturned);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await base.StartAsync(cancellationToken);
        Interlocked.Increment(ref _startCount);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _stopCount);
        await StopGate.Task;
        await base.StopAsync(cancellationToken);
        Volatile.Write(ref _stopReturned, true);
    }
}
