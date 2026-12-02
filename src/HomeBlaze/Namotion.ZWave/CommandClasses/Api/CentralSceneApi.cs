namespace Namotion.ZWave.CommandClasses;

/// <summary>Central Scene of an endpoint.</summary>
public sealed class CentralSceneApi : ZWaveCommandClassApi
{
    internal CentralSceneApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.CentralScene)
    {
    }

    /// <summary>Gets the supported scenes and key attributes the interview read, or null.</summary>
    public CentralSceneSupportedReport? Supported => Endpoint.GetCapabilityReport<CentralSceneSupportedReport>();

    /// <summary>Reads the supported scenes and key attributes.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<CentralSceneSupportedReport> GetSupportedAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<CentralSceneSupportedReport>(new CentralSceneSupportedGet(), cancellationToken: cancellationToken);
}
