using Microsoft.Extensions.Hosting;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// A hosted service of the host that detaches <see cref="Attachment"/> from <paramref name="subject"/> when it stops,
/// with the token that <paramref name="detachToken"/> selects from its stop token, and ignores a canceled detach.
/// </summary>
public sealed class DetachingHostedService(
    IInterceptorSubject subject, Func<CancellationToken, CancellationToken> detachToken) : IHostedService
{
    /// <summary>The attachment the stop detaches, set once it is attached.</summary>
    public IHostedServiceAttachment? Attachment { get; set; }

    /// <summary>Completes once the detach was called, before it is awaited.</summary>
    public TaskCompletionSource DetachCalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            var detach = subject.DetachHostedServiceAsync(Attachment!, detachToken(cancellationToken));
            DetachCalled.SetResult();
            await detach;
        }
        catch (OperationCanceledException)
        {
            // Refused while the host stops; the host stop stops the service instead.
        }
    }
}
