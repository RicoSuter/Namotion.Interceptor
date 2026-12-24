using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// The prices per kWh, all in one currency. Both default prices are required, because without them every saving would be 0.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class TariffConfiguration : IConfigurable
{
    /// <summary>
    /// Creates a tariff without prices.
    /// </summary>
    public TariffConfiguration()
    {
        Windows = [];
        Periods = [];
        Holidays = [];
    }

    /// <summary>
    /// The currency of the prices as a <see cref="CurrencyCode"/>, or null for the one of the language of the computer. It changes only how amounts
    /// are shown.
    /// </summary>
    [Configuration]
    public partial string? Currency { get; set; }

    /// <summary>
    /// What one kWh from the grid costs when no window applies, also in a period without a price of its own.
    /// </summary>
    [Configuration]
    public partial decimal? ImportPrice { get; set; }

    /// <summary>
    /// What one gets for one kWh into the grid when no window with an export price applies, also in a period without a price of its own.
    /// </summary>
    [Configuration]
    public partial decimal? ExportPrice { get; set; }

    /// <summary>
    /// The prices by day and time on the days that are in no period. They must not overlap.
    /// </summary>
    [Configuration]
    public partial TariffWindowConfiguration[] Windows { get; set; }

    /// <summary>
    /// The parts of the year with their own prices and windows. They must not overlap.
    /// </summary>
    [Configuration]
    public partial TariffPeriodConfiguration[] Periods { get; set; }

    /// <summary>
    /// The local dates that count as a Sunday.
    /// </summary>
    [Configuration]
    public partial DateOnly[] Holidays { get; set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // A configuration file may hold an explicit null.
    partial void OnWindowsChanging(ref TariffWindowConfiguration[] newValue, ref bool cancel) => newValue ??= [];

    partial void OnPeriodsChanging(ref TariffPeriodConfiguration[] newValue, ref bool cancel) => newValue ??= [];

    partial void OnHolidaysChanging(ref DateOnly[] newValue, ref bool cancel) => newValue ??= [];
}
