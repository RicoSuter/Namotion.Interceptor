using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A hosted subject whose start can wait for another instance to have stopped, the shape of a
/// replacement that takes over a resource its predecessor holds until its stop has completed.
/// </summary>
[InterceptorSubject]
public partial class HandOverSubject : IHostedService
{
    public partial string? Name { get; set; }

    /// <summary>Awaited by the start before it reports itself started.</summary>
    public Task StartPrecondition { get; init; } = Task.CompletedTask;

    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await StartPrecondition.WaitAsync(cancellationToken);
        Started.TrySetResult();
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Stopped.TrySetResult();
        return Task.CompletedTask;
    }
}
