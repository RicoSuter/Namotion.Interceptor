namespace Namotion.ZWave.CommandClasses;

/// <summary>Wake Up of an endpoint.</summary>
public sealed class WakeUpApi : ZWaveCommandClassApi
{
    internal WakeUpApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.WakeUp)
    {
    }

    /// <summary>Gets the wake-up interval and destination the interview read, or null.</summary>
    public WakeUpIntervalReport? Interval => Endpoint.GetCapabilityReport<WakeUpIntervalReport>();

    /// <summary>Gets the wake-up interval capabilities the interview read (version 2), or null.</summary>
    public WakeUpIntervalCapabilitiesReport? IntervalCapabilities => Endpoint.GetCapabilityReport<WakeUpIntervalCapabilitiesReport>();

    /// <summary>Reads the wake-up interval and the node the notifications go to.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<WakeUpIntervalReport> GetIntervalAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<WakeUpIntervalReport>(new WakeUpIntervalGet(), cancellationToken: cancellationToken);

    /// <summary>Sets the wake-up interval in seconds (0 for manual wake-up only) and the node the notifications go to.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task SetIntervalAsync(uint seconds, byte nodeId, CancellationToken cancellationToken = default) =>
        Endpoint.SendAsync(new WakeUpIntervalSet { Seconds = seconds, NodeId = nodeId }, cancellationToken);

    /// <summary>Reads the minimum, maximum, default and step of the wake-up interval (version 2).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<WakeUpIntervalCapabilitiesReport> GetIntervalCapabilitiesAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<WakeUpIntervalCapabilitiesReport>(new WakeUpIntervalCapabilitiesGet(), cancellationToken: cancellationToken);

    /// <summary>Tells the node that it may go back to sleep.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task SendNoMoreInformationAsync(CancellationToken cancellationToken = default) =>
        Endpoint.SendAsync(new WakeUpNoMoreInformation(), cancellationToken);
}
