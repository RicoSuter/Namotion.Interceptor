using System.Collections.Concurrent;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.History.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.History;

/// <summary>
/// Single source of truth for whether a property is recorded and whether the UI offers the history
/// action. Reads the HomeBlaze registry attribute (there is no IsState member on
/// <see cref="RegisteredSubjectProperty"/>: "is state" is the presence of the HomeBlaze:State attribute, which is one
/// check, and "is historized" is a second check that its merged StateMetadata has IsHistorized true, and
/// "has children" is <see cref="RegisteredSubjectProperty.CanContainSubjects"/>), then defers to
/// <see cref="IsHistorizableType"/> for the type half.
///
/// It lives here rather than in HomeBlaze.History.Abstractions because it is the one piece of
/// eligibility that needs the object graph, and that assembly is deliberately graph-free.
/// </summary>
public static class HistoryEligibility
{
    private static readonly ConcurrentDictionary<Type, bool> HistorizableTypes = new();

    /// <summary>
    /// Returns true if the property is a [State] property of a historizable type that does not turn history off.
    /// </summary>
    public static bool HasHistory(this RegisteredSubjectProperty property)
    {
        // The type checks first: the attribute lookup walks the properties of the subject.
        if (property.CanContainSubjects) return false;                             // structural (v1.1)
        if (!IsHistorizableType(property.Type)) return false;
        return property.TryGetAttribute(KnownAttributes.State)?.GetValue() is StateMetadata { IsHistorized: true };
    }

    /// <summary>Returns true if history records a value of <paramref name="propertyType"/> as JSON: a historizable type that is not a known scalar.</summary>
    public static bool IsRecordedAsJson(Type propertyType) =>
        !HistoryColumns.IsRecordable(propertyType) && IsHistorizableType(propertyType);

    /// <summary>
    /// Returns true if history can record a value of <paramref name="propertyType"/>: a known scalar
    /// (<see cref="HistoryColumns.IsRecordable"/>) or a type marked with <see cref="HistorizableAttribute"/>.
    /// </summary>
    internal static bool IsHistorizableType(Type propertyType) =>
        HistoryColumns.IsRecordable(propertyType) ||
        HistorizableTypes.GetOrAdd(
            Nullable.GetUnderlyingType(propertyType) ?? propertyType,
            static type => type.IsDefined(typeof(HistorizableAttribute), inherit: false));
}
