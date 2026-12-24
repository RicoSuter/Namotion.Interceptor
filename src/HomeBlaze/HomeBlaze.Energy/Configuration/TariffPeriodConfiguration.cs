using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// A part of the year with its own prices, the whole year by default. It may span the new year. Nothing of the times of the tariff applies in it.
/// </summary>
public sealed class TariffPeriodConfiguration
{
    /// <summary>
    /// The name of the period, for messages and dialogs.
    /// </summary>
    [Configuration]
    public string? Name { get; init; }

    /// <summary>
    /// The month of the first day, 1 to 12.
    /// </summary>
    [Configuration]
    public int FromMonth { get; init; } = 1;

    /// <summary>
    /// The first day in its month.
    /// </summary>
    [Configuration]
    public int FromDay { get; init; } = 1;

    /// <summary>
    /// The month of the last day, 1 to 12.
    /// </summary>
    [Configuration]
    public int ToMonth { get; init; } = 12;

    /// <summary>
    /// The last day in its month.
    /// </summary>
    [Configuration]
    public int ToDay { get; init; } = 31;

    /// <summary>
    /// What one kWh from the grid costs when no window applies, or null for the price of the tariff.
    /// </summary>
    [Configuration]
    public decimal? ImportPrice { get; init; }

    /// <summary>
    /// What one gets for one kWh into the grid when no window with an export price applies, or null for the price of the tariff.
    /// </summary>
    [Configuration]
    public decimal? ExportPrice { get; init; }

    /// <summary>
    /// The prices by day and time. They must not overlap.
    /// </summary>
    [Configuration]
    public TariffWindowConfiguration[] Windows { get; init; } = [];

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; init; }
}
