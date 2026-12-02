namespace Namotion.ZWave.CommandClasses;

/// <summary>Binary Switch of an endpoint.</summary>
public sealed class SwitchBinaryApi : ZWaveCommandClassApi
{
    internal SwitchBinaryApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.SwitchBinary)
    {
    }

    /// <summary>Reads the switch state.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SwitchBinaryReport> GetAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SwitchBinaryReport>(new SwitchBinaryGet(), cancellationToken: cancellationToken);

    /// <summary>Turns the switch on or off.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task SetAsync(bool isOn, CancellationToken cancellationToken = default) =>
        Endpoint.SendAsync(new SwitchBinarySet { TargetValue = isOn ? SwitchBinaryTargetValue.On : SwitchBinaryTargetValue.Off }, cancellationToken);
}
