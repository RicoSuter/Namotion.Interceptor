using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Registry.Tests.Models;

/// <summary>
/// Runs after the changed subject inherited the context, which is after its own children attached.
/// </summary>
[RunsAfter(typeof(ContextInheritanceHandler))]
public sealed class AfterInheritanceHandler(Action<SubjectLifecycleChange> handle) : ILifecycleHandler
{
    public void HandleLifecycleChange(SubjectLifecycleChange change) => handle(change);
}
