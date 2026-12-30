using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.History;

/// <summary>
/// Single source of truth for whether a property is recorded and whether the UI offers the history action.
/// <see cref="RegisteredSubjectProperty"/> has no IsState member, so "is state" is the HomeBlaze:State registry
/// attribute, and "is historized" is IsHistorized on its merged StateMetadata.
///
/// It lives here rather than in HomeBlaze.History.Abstractions because it is the one piece of
/// eligibility that needs the object graph, and that assembly is deliberately graph-free.
/// </summary>
public static class HistoryEligibility
{
    // Weak, so that the types of an unloaded plugin are not kept alive; the two shared boxes avoid an allocation per type.
    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> IsHistorizableByType = new();
    private static readonly StrongBox<bool> Historizable = new(true);
    private static readonly StrongBox<bool> NotHistorizable = new(false);

    /// <summary>
    /// Returns true if the property is a [State] property of a historizable type that publishes its changes and does not turn history off.
    /// </summary>
    public static bool HasHistory(this RegisteredSubjectProperty property)
    {
        // The type checks first: the attribute lookup walks the properties of the subject.
        if (property.CanContainSubjects) return false;                             // structural (v1.1)
        if (!IsHistorizableType(property.Type)) return false;
        return property.TryGetAttribute(KnownAttributes.State)?.GetValue() is StateMetadata { IsHistorized: true, PublishesChanges: true };
    }

    /// <summary>Returns true if history records a value of <paramref name="propertyType"/> as JSON: a historizable type that is not a known scalar.</summary>
    public static bool IsRecordedAsJson(Type propertyType) =>
        !HistoryColumns.IsRecordable(propertyType) && IsMarkedHistorizable(propertyType);

    /// <summary>
    /// Returns true if history can record a value of <paramref name="propertyType"/>: a known scalar
    /// (<see cref="HistoryColumns.IsRecordable"/>) or a type marked with <see cref="HistorizableAttribute"/>.
    /// </summary>
    internal static bool IsHistorizableType(Type propertyType) =>
        HistoryColumns.IsRecordable(propertyType) || IsMarkedHistorizable(propertyType);

    private static bool IsMarkedHistorizable(Type propertyType) =>
        IsHistorizableByType.GetValue(
            propertyType,
            static type => (Nullable.GetUnderlyingType(type) ?? type).IsDefined(typeof(HistorizableAttribute), inherit: false)
                ? Historizable
                : NotHistorizable).Value;
}
