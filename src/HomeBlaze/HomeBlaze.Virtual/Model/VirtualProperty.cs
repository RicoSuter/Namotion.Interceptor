using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Virtual.Model;

/// <summary>
/// An entry of the properties of a virtual subject: an expression property with <see cref="Expression"/>, a binding
/// property with <see cref="Path"/>, an integral with <see cref="Integral"/>, a JSON property with <see cref="Json"/>, or a
/// nested subject with <see cref="Properties"/>, exactly one of them. A JSON entry with <see cref="Items"/> is a list.
/// </summary>
public sealed record VirtualProperty
{
    /// <summary>The expression of a read-only property, recalculated when a value it reads changes.</summary>
    [Configuration]
    public string? Expression { get; init; }

    /// <summary>The path of the property that a binding property reads and writes.</summary>
    [Configuration]
    public string? Path { get; init; }

    /// <summary>
    /// The expression of a read-only property that adds up its value over time, in value times hours, such as a power in
    /// watts into an energy in watt hours. It continues from its last recorded value after a restart.
    /// </summary>
    [Configuration]
    public string? Integral { get; init; }

    /// <summary>
    /// The JMESPath query of a read-only property that takes its value from the JSON answer of <see cref="Source"/>; only
    /// an HTTP subject has such entries.
    /// </summary>
    [Configuration]
    public string? Json { get; init; }

    /// <summary>The name of the source whose answer a JSON entry queries; only a JSON entry has one.</summary>
    [Configuration]
    public string? Source { get; init; }

    /// <summary>The type of the value of the property; <see cref="VirtualDataType.Number"/> for an integral.</summary>
    [Configuration]
    public VirtualDataType? DataType { get; init; }

    /// <summary>Makes the property state: shown, recorded in history and exposed by servers.</summary>
    [Configuration]
    public VirtualState? State { get; init; }

    /// <summary>The registry attributes of the property, by name; a nested subject has none.</summary>
    [Configuration]
    public IReadOnlyDictionary<string, VirtualProperty>? Attributes { get; init; }

    /// <summary>The entries of a nested subject, by name.</summary>
    [Configuration]
    public IReadOnlyDictionary<string, VirtualProperty>? Properties { get; init; }

    /// <summary>
    /// The JMESPath query on each item of a list whose result, text or a number, keys the item's child subject; only a
    /// list has one.
    /// </summary>
    [Configuration]
    public string? Key { get; init; }

    /// <summary>
    /// The entries of each child subject of a list, by name: JSON entries without a source, which query the item, and
    /// expression entries. Marks a JSON entry as a list.
    /// </summary>
    [Configuration]
    public IReadOnlyDictionary<string, VirtualProperty>? Items { get; init; }
}
