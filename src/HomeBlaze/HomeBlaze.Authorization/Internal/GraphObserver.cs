using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Observes the structure of the graph for <see cref="AuthorizationService"/>: tells it when an <see cref="Authorization"/>
/// or a <see cref="Role"/> attaches or detaches and when a subject without a parent property does, as the root does.
/// Thread-safe.
/// </summary>
// After the registry, so that a rebuild started by a change finds the subject among the known subjects, or no longer.
// The context has no way to remove a service, so Detach lets go of a disposed service while the observer stays. The
// root provider is not asked here whether the subject is the root: resolving it can construct services while the
// lifecycle lock is held, so the service compares it on the thread pool.
[RunsAfter(typeof(SubjectRegistry))]
internal sealed class GraphObserver(Action rolesChanged, Action parentlessSubjectChanged) : ILifecycleHandler
{
    private Action? _rolesChanged = rolesChanged;
    private Action? _parentlessSubjectChanged = parentlessSubjectChanged;

    /// <summary>Stops telling the service about changes, so that the context no longer holds it.</summary>
    public void Detach()
    {
        Volatile.Write(ref _rolesChanged, null);
        Volatile.Write(ref _parentlessSubjectChanged, null);
    }

    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (change.Subject is Authorization or Role)
        {
            Volatile.Read(ref _rolesChanged)?.Invoke();
        }
        else if (change.Property is null)
        {
            Volatile.Read(ref _parentlessSubjectChanged)?.Invoke();
        }
    }
}
