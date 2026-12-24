using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Site;

/// <summary>
/// A house battery in the graph. Several batteries of a site count as one large battery.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class BatteryReference : IConfigurable
{
    /// <summary>
    /// Creates a reference without paths.
    /// </summary>
    public BatteryReference()
    {
        RoundTripEfficiency = 0.9m;
    }

    /// <summary>
    /// The path of a property with the level from 0 to 1 that history records.
    /// </summary>
    [Configuration]
    [SubjectPath(ValueTypes = [typeof(INumber<>)])]
    public partial string? LevelPath { get; set; }

    /// <summary>
    /// The path of a property with the power in W that history records. Without a value, as many batteries report it while they are idle, the
    /// power counts as 0 as long as the level stays the same.
    /// </summary>
    [Configuration]
    [SubjectPath(ValueTypes = [typeof(INumber<>)])]
    public partial string? PowerPath { get; set; }

    /// <summary>
    /// Whether the power is above 0 while the battery charges. Otherwise it must be above 0 while it discharges.
    /// </summary>
    [Configuration]
    public partial bool IsInverted { get; set; }

    /// <summary>
    /// The usable energy in kWh of the full battery, required.
    /// </summary>
    [Configuration]
    public partial decimal? Capacity { get; set; }

    /// <summary>
    /// The level from 0 to 1 down to which the battery supplies the house, 0 by default.
    /// </summary>
    [Configuration]
    public partial decimal ReserveLevel { get; set; }

    /// <summary>
    /// The most the battery charges with in W, required.
    /// </summary>
    [Configuration]
    public partial decimal? MaximumChargePower { get; set; }

    /// <summary>
    /// The most the battery supplies in W, required.
    /// </summary>
    [Configuration]
    public partial decimal? MaximumDischargePower { get; set; }

    /// <summary>
    /// The share of the charged energy that comes out again, above 0 and at most 1, 0.9 by default.
    /// </summary>
    [Configuration]
    public partial decimal RoundTripEfficiency { get; set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
