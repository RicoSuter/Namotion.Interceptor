namespace Namotion.ZWave.CommandClasses;

/// <summary>Manufacturer Specific of an endpoint.</summary>
public sealed class ManufacturerSpecificApi : ZWaveCommandClassApi
{
    internal ManufacturerSpecificApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.ManufacturerSpecific)
    {
    }

    /// <summary>Reads the manufacturer, product type and product ID.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<ManufacturerSpecificReport> GetAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<ManufacturerSpecificReport>(new ManufacturerSpecificGet(), cancellationToken: cancellationToken);
}
