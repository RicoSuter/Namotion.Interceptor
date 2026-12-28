using System.Text.Json.Serialization;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// The devices a block definition is suggested for, compared with the Common model (model 1).
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed class SunSpecBlockMatch
{
    [JsonPropertyName("manufacturer")]
    public required string Manufacturer { get; init; }

    [JsonPropertyName("model")]
    public string? Model { get; init; }

    /// <summary>
    /// Gets whether <paramref name="manufacturer"/> equals <see cref="Manufacturer"/> and, when <see cref="Model"/> is
    /// set, <paramref name="model"/> starts with it; both case-insensitive and trimmed.
    /// </summary>
    public bool IsMatch(string? manufacturer, string? model)
        => string.Equals(manufacturer?.Trim(), Manufacturer.Trim(), StringComparison.OrdinalIgnoreCase) &&
           (Model is null || (model?.Trim().StartsWith(Model.Trim(), StringComparison.OrdinalIgnoreCase) ?? false));
}
