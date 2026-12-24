using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Site;

/// <summary>
/// The power of a meter in the graph.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class PowerMeterReference : IConfigurable
{
    /// <summary>
    /// The path of a property with a power in W that history records.
    /// </summary>
    [Configuration]
    [SubjectPath(ValueTypes = [typeof(INumber<>)])]
    public partial string? Path { get; set; }

    /// <summary>
    /// Whether the property has the opposite sign of the expected one. Expected is above 0 for import at a grid meter, and above 0 for
    /// production at a production meter.
    /// </summary>
    [Configuration]
    public partial bool IsInverted { get; set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
