using System.Collections.Frozen;

namespace Namotion.Interceptor.Tracking.Derived;

/// <summary>
/// Records the values of the derived properties of a subject before its attach makes it observable, see "Attach" in
/// docs/design/tracking-derived-properties.md.
/// </summary>
internal static class DerivedPropertyBaseline
{
    /// <summary>
    /// Records the value of each derived property of <paramref name="subject"/> that is not attached and has none
    /// recorded yet. Called before the lifecycle handlers of <paramref name="context"/> run for the attach: they make
    /// the subject resolvable (the registry) and publish its writes (context inheritance).
    /// </summary>
    internal static void CaptureAll(IInterceptorSubject subject, IInterceptorSubjectContext context)
    {
        // Not while a getter is evaluated: one that attaches a new subject on every evaluation, which reads the getter in
        // turn, would multiply its nested evaluations with a second one per level.
        if (DerivedPropertyRecorder.EvaluationDepth > 0 || context.GetServices<DerivedPropertyChangeHandler>().IsEmpty)
        {
            return;
        }

        // The dictionaries of generated and dynamic subjects are frozen, whose values enumerate without allocating.
        var properties = subject.Properties;
        if (properties is FrozenDictionary<string, SubjectPropertyMetadata> frozen)
        {
            foreach (ref readonly var metadata in frozen.Values.AsSpan())
            {
                Capture(subject, metadata);
            }

            return;
        }

        foreach (var metadata in properties.Values)
        {
            Capture(subject, metadata);
        }
    }

    private static void Capture(IInterceptorSubject subject, in SubjectPropertyMetadata metadata)
    {
        if (metadata.IsDerived && metadata.GetValue is not null)
        {
            DerivedPropertyOwnership.CaptureAttachBaseline(new PropertyReference(subject, metadata.Name));
        }
    }
}
