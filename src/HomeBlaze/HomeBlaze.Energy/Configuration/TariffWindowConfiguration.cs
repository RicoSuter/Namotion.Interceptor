using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// The price for a time of the day.
/// </summary>
public sealed class TariffWindowConfiguration
{
    /// <summary>
    /// The days on which the window applies, every day by default.
    /// </summary>
    [Configuration]
    public TariffDays Days { get; init; } = TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday;

    /// <summary>
    /// The local time at which the window starts.
    /// </summary>
    [Configuration]
    public TimeOnly From { get; init; }

    /// <summary>
    /// The local time at which the window ends, 00:00 for the end of the day. Before <see cref="From"/>, the window covers the evening and the
    /// early morning of the same day.
    /// </summary>
    [Configuration]
    public TimeOnly To { get; init; }

    /// <summary>
    /// What one kWh from the grid costs, required.
    /// </summary>
    [Configuration]
    public decimal? ImportPrice { get; init; }

    /// <summary>
    /// What one gets for one kWh into the grid, or null for the one at every other time of its period or tariff.
    /// </summary>
    [Configuration]
    public decimal? ExportPrice { get; init; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; init; }
}
