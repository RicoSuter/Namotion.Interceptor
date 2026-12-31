using System.Text.Json.Serialization;

namespace Namotion.Matter.Generator;

/// <summary>A type that replaces the model's type of an attribute or field, see <see cref="GeneratorOverrides.Types"/>.</summary>
public sealed class TypeOverride
{
    /// <summary>Gets the type the model declares, which must match exactly.</summary>
    [JsonPropertyName("from")]
    public required string From { get; init; }

    /// <summary>
    /// Gets the type that replaces it: <c>elapsed-s</c> (from <c>uint32</c> or <c>epoch-s</c>), <c>elapsed-s16</c>
    /// (from <c>uint16</c>), <c>elapsed-s8</c> (from <c>uint8</c>), <c>offset-s16</c> (from <c>int16</c>),
    /// <c>offset-s32</c> (from <c>int32</c>), or the name of an enum (from <c>enum8</c>, <c>enum16</c>, <c>uint8</c> or
    /// <c>uint16</c>).
    /// </summary>
    [JsonPropertyName("to")]
    public required string To { get; init; }
}
