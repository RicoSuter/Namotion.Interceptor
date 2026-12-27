using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>
/// Starts <see cref="InterceptorHostingExtensions.WaitForHostedServicesStoppedAsync"/> from a subject's
/// context detach, which, registered ahead of the hosting handler, runs before that handler has
/// enqueued the subject's stop.
/// </summary>
public sealed class WaitStartingLifecycleHandler : ILifecycleHandler
{
    private Task? _wait;

    /// <summary>The wait started for the last detached <see cref="StopGatedHostedSubject"/>, or null.</summary>
    public Task? Wait => Volatile.Read(ref _wait);

    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (change is { IsContextDetach: true, Subject: StopGatedHostedSubject subject })
        {
            Volatile.Write(ref _wait, subject.WaitForHostedServicesStoppedAsync(CancellationToken.None));
        }
    }
}
