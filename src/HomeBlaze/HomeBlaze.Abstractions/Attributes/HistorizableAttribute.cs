namespace HomeBlaze.Abstractions.Attributes;

/// <summary>
/// Marks a type whose values the history records as JSON. A [State] property of this type is recorded unless it sets
/// <see cref="StateAttribute.IsHistorized"/> to false. It applies to the exact type and is not inherited by derived types.
/// </summary>
/// <remarks>
/// History stores a value with camelCase member names and without null members, and keeps every row it stored.
/// Renaming or repurposing a member changes the shape of new rows only, so add members instead.
/// </remarks>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, Inherited = false)]
public sealed class HistorizableAttribute : Attribute
{
}
