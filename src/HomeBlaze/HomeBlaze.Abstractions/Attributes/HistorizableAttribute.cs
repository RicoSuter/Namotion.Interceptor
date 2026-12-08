namespace HomeBlaze.Abstractions.Attributes;

/// <summary>
/// Marks a type whose values the history records as JSON. A [State] property of this type is recorded unless it sets
/// <see cref="StateAttribute.IsHistorized"/> to false. It applies to the exact type and is not inherited by derived types.
/// </summary>
/// <remarks>
/// History stores every public property and field of the declared property type (members only a derived type adds are not stored), with camelCase member names and without null members, and
/// keeps every row it stored. A type with a secret member, such as one marked with <see cref="ConfigurationAttribute.IsSecret"/>,
/// must therefore not be marked historizable.
/// Renaming or repurposing a member changes the shape of new rows only, so add members instead.
/// The type must be immutable and a new instance must be assigned on every change: history serializes the value when
/// it records it, which is later than the change, and an in-place mutation raises no change.
/// </remarks>
[AttributeUsage(AttributeTargets.Struct | AttributeTargets.Class, Inherited = false)]
public sealed class HistorizableAttribute : Attribute
{
}
