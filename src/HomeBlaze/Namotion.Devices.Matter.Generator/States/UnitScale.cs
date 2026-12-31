using System.Text.Json.Serialization;
using HomeBlaze.Abstractions.Attributes;

namespace Namotion.Devices.Matter.Generator.States;

/// <summary>The HomeBlaze unit of a Matter value, and how its wire value converts to it.</summary>
public sealed class UnitScale
{
    /// <summary>Gets the HomeBlaze unit.</summary>
    [JsonPropertyName("unit")]
    public required StateUnit Unit { get; init; }

    /// <summary>Gets the HomeBlaze value of one wire step: 1 (the default), an integer, or 1 divided by an integer.</summary>
    [JsonPropertyName("factor")]
    public decimal? Factor { get; init; }

    /// <summary>Gets the name of a conversion that is no factor, <c>LogLux</c>, or null.</summary>
    [JsonPropertyName("conversion")]
    public string? Conversion { get; init; }
}
