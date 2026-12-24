using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Energy.Allocation.Inputs;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// How fast loads in mode Optimize react to the surplus. A setting of a load that is null is taken from the manager, and a setting of the
/// manager that is null has its default. Every duration must be from zero to one day.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class TimingConfiguration : IConfigurable
{
    /// <summary>
    /// The longest allowed duration.
    /// </summary>
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromDays(1);

    /// <summary>
    /// The default of <see cref="StartDelay"/>.
    /// </summary>
    public static readonly TimeSpan DefaultStartDelay = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The default of <see cref="StopDelay"/>.
    /// </summary>
    public static readonly TimeSpan DefaultStopDelay = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The default of <see cref="MinimumOnTime"/>.
    /// </summary>
    public static readonly TimeSpan DefaultMinimumOnTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The default of <see cref="MinimumOffTime"/>.
    /// </summary>
    public static readonly TimeSpan DefaultMinimumOffTime = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The default of <see cref="ChangeInterval"/>.
    /// </summary>
    public static readonly TimeSpan DefaultChangeInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How long there must be enough surplus and room in the circuits before a load starts, 5 min by default.
    /// </summary>
    [Configuration]
    public partial TimeSpan? StartDelay { get; set; }

    /// <summary>
    /// How long there must be too little surplus before a load stops, 5 min by default.
    /// </summary>
    [Configuration]
    public partial TimeSpan? StopDelay { get; set; }

    /// <summary>
    /// How long a load runs at least, 10 min by default.
    /// </summary>
    [Configuration]
    public partial TimeSpan? MinimumOnTime { get; set; }

    /// <summary>
    /// How long a load stays off at least, 10 min by default.
    /// </summary>
    [Configuration]
    public partial TimeSpan? MinimumOffTime { get; set; }

    /// <summary>
    /// How long a load keeps its power at least before it changes, 1 min by default.
    /// </summary>
    [Configuration]
    public partial TimeSpan? ChangeInterval { get; set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Replaces the options for which this has a value.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A duration is not from zero to one day.</exception>
    internal LoadOptions ApplyTo(LoadOptions options) => options with
    {
        StartDelay = StartDelay ?? options.StartDelay,
        StopDelay = StopDelay ?? options.StopDelay,
        MinimumOnTime = MinimumOnTime ?? options.MinimumOnTime,
        MinimumOffTime = MinimumOffTime ?? options.MinimumOffTime,
        ChangeInterval = ChangeInterval ?? options.ChangeInterval
    };
}
