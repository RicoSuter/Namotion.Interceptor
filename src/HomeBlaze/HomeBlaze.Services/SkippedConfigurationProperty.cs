using System.Text.Json;

namespace HomeBlaze.Services;

/// <summary>
/// A configuration property that <see cref="ConfigurableSubjectSerializer"/> left as it was, because the
/// JSON value for it could not be applied.
/// </summary>
/// <param name="PropertyName">The name of the property as it is declared, whatever the naming of the JSON is.</param>
/// <param name="PropertyType">The type of the property.</param>
/// <param name="Json">The JSON text of the value.</param>
/// <param name="Exception">
/// Why the value could not be applied: a <see cref="JsonException"/> for one that does not convert, a
/// <see cref="NotSupportedException"/> for one that the JSON reader does not support, such as a subject without a type
/// discriminator, or what the constructor of a nested subject or the setter of the property threw.
/// </param>
public sealed record SkippedConfigurationProperty(
    string PropertyName, Type PropertyType, string Json, Exception Exception)
{
    /// <summary>
    /// The <c>$type</c> names in <see cref="Json"/> that no loaded type had when the value was read, such as that of a
    /// plugin; empty when the value was skipped for another reason only.
    /// </summary>
    public IReadOnlyList<string> UnknownTypeNames { get; init; } = [];

    /// <summary>
    /// Whether the value could not be created although it is readable, such as because the constructor of a nested subject
    /// threw. It may work the next time.
    /// </summary>
    public bool IsCreationFailed { get; init; }

    /// <summary>
    /// The JSON of the value that the property had after the configuration was read, by which a save finds out whether it
    /// was changed since. Null when the configuration did not have the property and its default was skipped.
    /// </summary>
    // With plaintext secrets, so it must not be logged or written.
    internal string? CurrentJson { get; init; }
}
