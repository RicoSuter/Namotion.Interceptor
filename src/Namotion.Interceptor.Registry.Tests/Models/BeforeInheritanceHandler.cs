using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Registry.Tests.Models;

/// <summary>
/// Runs before the changed subject inherits the context, which is before its own children attach.
/// </summary>
[RunsAfter(typeof(SubjectRegistry))]
[RunsBefore(typeof(ContextInheritanceHandler))]
public sealed class BeforeInheritanceHandler(Action<SubjectLifecycleChange> handle) : ILifecycleHandler
{
    public void HandleLifecycleChange(SubjectLifecycleChange change) => handle(change);
}
