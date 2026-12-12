using System.Diagnostics;
using System.Runtime.CompilerServices;
using Namotion.Interceptor.Tracking.Derived;

namespace Namotion.Interceptor.Registry;

/// <summary>
/// The getter of a dynamic derived property that gives the default of the property's type to a read during its own
/// evaluation and reports each property once through <see cref="Trace"/>. See "Dependency cycles" in
/// docs/design/tracking-derived-properties.md.
/// </summary>
/// <remarks>An instance belongs to the property of one subject, so its getter is only called with that subject.</remarks>
internal sealed class DerivedGetterReentrancyGuard(string name, Type type, Func<IInterceptorSubject, object?> getValue)
{
    /// <summary>The most evaluations of one getter that run nested in each other on one thread; the bound is per getter.</summary>
    internal const int MaxNesting = 32;

    // The getters that this thread evaluates with the derived evaluation depth they started at, innermost last.
    [ThreadStatic]
    private static List<(DerivedGetterReentrancyGuard Guard, int Depth)>? _active;

    private int _hasReported;

    public object? GetValue(IInterceptorSubject subject)
    {
        var active = _active ??= [];
        var depth = DerivedEvaluation.Depth;
        if (IsReentry(active, depth))
        {
            Report(subject);
            return CreateDefault();
        }

        active.Add((this, depth));
        try
        {
            return getValue(subject);
        }
        finally
        {
            active.RemoveAt(active.Count - 1);
        }
    }

    // A deeper read is a recalculation nested in the evaluation, which must record its dependencies, so it runs the getter.
    // The bound stops a getter that starts a nested evaluation of itself on every evaluation from overflowing the stack.
    private bool IsReentry(List<(DerivedGetterReentrancyGuard Guard, int Depth)> active, int depth)
    {
        var nesting = 0;
        for (var index = active.Count - 1; index >= 0; index--)
        {
            var entry = active[index];
            if (ReferenceEquals(entry.Guard, this) && (entry.Depth == depth || ++nesting >= MaxNesting))
            {
                return true;
            }
        }

        return false;
    }

    // Boxed, so that a property of a non-nullable value type reads a value of its type.
    private object? CreateDefault()
    {
        return type.IsValueType && Nullable.GetUnderlyingType(type) is null
            ? RuntimeHelpers.GetUninitializedObject(type)
            : null;
    }

    private void Report(IInterceptorSubject subject)
    {
        if (Interlocked.Exchange(ref _hasReported, 1) == 0)
        {
            try
            {
                Trace.TraceWarning(
                    $"The derived property {name} of {subject.GetType().Name} is read again during its own evaluation (a cycle, or {MaxNesting} nested evaluations of its getter) and gives the default of its type for that read.");
            }
            catch (Exception)
            {
                // A failing trace listener must not turn the reentry into an exception from the read.
            }
        }
    }
}
