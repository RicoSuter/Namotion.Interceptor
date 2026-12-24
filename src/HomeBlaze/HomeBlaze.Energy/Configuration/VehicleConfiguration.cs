using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Vehicles;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// A car that charges at a charger, with the level that it should always have.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class VehicleConfiguration : IConfigurable
{
    /// <summary>
    /// Creates a car without a path.
    /// </summary>
    public VehicleConfiguration()
    {
        MinimumLevel = 0.3m;
        Efficiency = 0.9m;
    }

    /// <summary>
    /// The path of the car or of the part of it that reports its charge level, required.
    /// </summary>
    [Configuration]
    [SubjectPath(typeof(IVehicleChargingState))]
    public partial string? VehiclePath { get; set; }

    /// <summary>
    /// The usable energy in kWh of the full battery, above 0, required.
    /// </summary>
    [Configuration]
    public partial decimal? Capacity { get; set; }

    /// <summary>
    /// The level from 0 to 1 below which the car charges at once at full power, also without any surplus. 0.3 by default, 0 for never.
    /// </summary>
    [Configuration]
    public partial decimal MinimumLevel { get; set; }

    /// <summary>
    /// The share of the energy from the charger that reaches the battery, above 0 and at most 1. 0.9 by default.
    /// </summary>
    [Configuration]
    public partial decimal Efficiency { get; set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
