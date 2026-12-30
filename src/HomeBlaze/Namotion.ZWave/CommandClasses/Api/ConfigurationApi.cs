namespace Namotion.ZWave.CommandClasses;

/// <summary>Configuration of an endpoint.</summary>
public sealed class ConfigurationApi : ZWaveCommandClassApi
{
    internal ConfigurationApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.Configuration)
    {
    }

    /// <summary>Reads the value of a parameter.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<ConfigurationReport> GetAsync(byte parameter, CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<ConfigurationReport>(
            new ConfigurationGet { ParameterNumber = parameter },
            report => report.ParameterNumber == parameter,
            cancellationToken);

    /// <summary>Sets a parameter to a signed value of <paramref name="size"/> bytes (1, 2 or 4).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The size is not 1, 2 or 4, or the value does not fit it; thrown before anything is queued.</exception>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task SetAsync(byte parameter, int value, byte size, CancellationToken cancellationToken = default) =>
        Endpoint.SendAsync(ConfigurationSet.Create(parameter, value, size), cancellationToken);

    /// <summary>Restores the default value of a parameter.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task ResetToDefaultAsync(byte parameter, CancellationToken cancellationToken = default) =>
        Endpoint.SendAsync(ConfigurationSet.CreateDefault(parameter), cancellationToken);
}
