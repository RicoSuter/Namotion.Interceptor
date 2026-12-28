using System.Collections.Frozen;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Tracking.Derived;

/// <summary>
/// Records the value of each derived property of a subject that attaches, as one of the first lifecycle handlers,
/// before those that make the subject observable, such as the registry, or publish its writes, such as context
/// inheritance. The derived properties attach only after the subject's handlers ran, and an attach whose value differs
/// from the recorded one publishes the difference, see "Attach" in docs/design/tracking-derived-properties.md.
/// </summary>
[RunsFirst]
internal sealed class DerivedPropertyBaselineHandler : ILifecycleHandler
{
    /// <inheritdoc />
    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        if (change.IsContextAttach)
        {
            CaptureBaselines(change.Subject);
        }
    }

    /// <summary>
    /// Records the value of each derived property of <paramref name="subject"/> that is not attached and has none
    /// recorded yet.
    /// </summary>
    internal static void CaptureBaselines(IInterceptorSubject subject)
    {
        // A getter that attaches a new subject on every evaluation, which reads the getter in turn, would multiply its
        // nested evaluations with a second one per level.
        if (DerivedPropertyRecorder.EvaluationDepth > 0)
        {
            return;
        }

        // The dictionaries of generated and dynamic subjects are frozen, whose values enumerate without allocating.
        var properties = subject.Properties;
        if (properties is FrozenDictionary<string, SubjectPropertyMetadata> frozen)
        {
            foreach (ref readonly var metadata in frozen.Values.AsSpan())
            {
                CaptureBaseline(subject, metadata);
            }

            return;
        }

        foreach (var metadata in properties.Values)
        {
            CaptureBaseline(subject, metadata);
        }
    }

    private static void CaptureBaseline(IInterceptorSubject subject, in SubjectPropertyMetadata metadata)
    {
        if (metadata.IsDerived && metadata.GetValue is not null)
        {
            DerivedPropertyOwnership.CaptureAttachBaseline(new PropertyReference(subject, metadata.Name));
        }
    }
}
