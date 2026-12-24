using System.Text.Json;
using System.Text.Json.Serialization;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// The limits of an electrical circuit that loads are connected to. Only the loads of the manager count, not other consumers.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class CircuitConfiguration : IConfigurable
{
    /// <summary>
    /// The name of the circuit that supplies this one, or null.
    /// </summary>
    [Configuration]
    public partial string? Parent { get; set; }

    /// <summary>
    /// The most the circuit may carry in W, or null without a limit.
    /// </summary>
    [Configuration]
    public partial decimal? MaximumPower { get; set; }

    /// <summary>
    /// The most one phase of the circuit may carry in A, or null without a limit.
    /// </summary>
    [Configuration]
    public partial decimal? MaximumCurrent { get; set; }

    /// <summary>
    /// Whether the devices keep the limit themselves, such as chargers that share their power.
    /// </summary>
    /// <remarks>
    /// This is the safer setup. Otherwise only the manager protects the circuit, and only while it controls the devices. While it is off or cannot reach them,
    /// the limits that are set at the devices must add up to no more than the circuit carries, or the circuit can be overloaded.
    /// </remarks>
    [Configuration]
    public partial bool IsEnforcedByDevices { get; set; }

    /// <summary>
    /// The keys in the configuration file that name no setting, such as a misspelled one. They make the configuration invalid and are saved back.
    /// </summary>
    [JsonExtensionData]
    [JsonInclude]
    internal Dictionary<string, JsonElement>? UnknownSettings { get; set; }

    /// <inheritdoc />
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
