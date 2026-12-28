using System.ComponentModel;

namespace Namotion.Interceptor.Tracking.Derived;

/// <summary>The evaluations of derived getters on the current thread. Infrastructure for the registry.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class DerivedEvaluation
{
    /// <summary>
    /// The number of derived property recalculations running nested on this thread. 0 when none runs; a getter run by a
    /// plain read does not count, and neither does a recording suspended while a write in a getter runs lifecycle
    /// handlers or queued deliveries.
    /// </summary>
    /// <remarks>See "Dependency cycles" in docs/design/tracking-derived-properties.md.</remarks>
    public static int Depth => DerivedPropertyRecorder.EvaluationDepth;
}
