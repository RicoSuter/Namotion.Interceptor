namespace Namotion.ZWave.CommandClasses;

/// <summary>Battery of an endpoint.</summary>
public sealed class BatteryApi : ZWaveCommandClassApi
{
    internal BatteryApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.Battery)
    {
    }

    /// <summary>Reads the battery level.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<BatteryReport> GetAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<BatteryReport>(new BatteryGet(), cancellationToken: cancellationToken);
}
