using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Surplus;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Site;

/// <summary>
/// The meters and batteries of a house, and how its loads share the battery.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class EnergySite : IConfigurable
{
    /// <summary>
    /// The <see cref="Voltage"/> without a setting.
    /// </summary>
    public const decimal DefaultVoltage = 230m;

    /// <summary>
    /// The lowest allowed <see cref="Voltage"/>.
    /// </summary>
    public const decimal MinimumVoltage = 100m;

    /// <summary>
    /// The highest allowed <see cref="Voltage"/>.
    /// </summary>
    public const decimal MaximumVoltage = 250m;

    /// <summary>
    /// Creates a site without meters.
    /// </summary>
    public EnergySite()
    {
        var defaults = new SiteOptions();
        GridMeters = [];
        ProductionMeters = [];
        ProductionIncludesBattery = true;
        Batteries = [];
        PriorityLevel = defaults.PriorityLevel;
        BufferLevel = defaults.BufferLevel;
        BufferStartLevel = defaults.BufferStartLevel;
        ResidualPower = defaults.ResidualPower;
        Voltage = DefaultVoltage;
    }

    /// <summary>
    /// The meters at the connection to the grid, at least one. Their powers are added.
    /// </summary>
    [Configuration]
    public partial PowerMeterReference[] GridMeters { get; set; }

    /// <summary>
    /// The meters of the PV, such as its inverters. Their powers are added.
    /// </summary>
    [Configuration]
    public partial PowerMeterReference[] ProductionMeters { get; set; }

    /// <summary>
    /// Whether the production also contains what the batteries charge and discharge, as at an inverter that the batteries are connected to.
    /// True by default.
    /// </summary>
    [Configuration]
    public partial bool ProductionIncludesBattery { get; set; }

    /// <summary>
    /// The house batteries, none for a house without one.
    /// </summary>
    [Configuration]
    public partial BatteryReference[] Batteries { get; set; }

    /// <summary>
    /// The battery level from 0 to 1 below which the battery charges before loads get surplus, 0.4 by default.
    /// </summary>
    [Configuration]
    public partial decimal PriorityLevel { get; set; }

    /// <summary>
    /// The battery level from 0 to 1 from which the battery keeps running loads at their minimum. 1 switches it off, which is the default. Lower
    /// values must be above the reserve of the battery.
    /// </summary>
    [Configuration]
    public partial decimal BufferLevel { get; set; }

    /// <summary>
    /// The battery level from 0 to 1 from which loads may start from the battery. 1 switches it off, which is the default. Lower values must be
    /// above the reserve of the battery.
    /// </summary>
    [Configuration]
    public partial decimal BufferStartLevel { get; set; }

    /// <summary>
    /// The power in W that is kept back from the surplus, 100 by default.
    /// </summary>
    [Configuration]
    public partial decimal ResidualPower { get; set; }

    /// <summary>
    /// The nominal voltage in V of a phase, with which powers and currents are converted, from 100 to 250. 230 by default.
    /// </summary>
    [Configuration]
    public partial decimal Voltage { get; set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // A configuration file may hold an explicit null.
    partial void OnGridMetersChanging(ref PowerMeterReference[] newValue, ref bool cancel) => newValue ??= [];

    partial void OnProductionMetersChanging(ref PowerMeterReference[] newValue, ref bool cancel) => newValue ??= [];

    partial void OnBatteriesChanging(ref BatteryReference[] newValue, ref bool cancel) => newValue ??= [];
}
