namespace Namotion.ZWave.CommandClasses;

/// <summary>Basic of an endpoint.</summary>
public sealed class BasicApi : ZWaveCommandClassApi
{
    internal BasicApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.Basic)
    {
    }

    /// <summary>Reads the value.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<BasicReport> GetAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<BasicReport>(new BasicGet(), cancellationToken: cancellationToken);

    /// <summary>Sets the value: 0 to 99, or 0xFF for on at the last level.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is neither 0 to 99 nor 0xFF; thrown before anything is queued.</exception>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task SetAsync(byte value, CancellationToken cancellationToken = default)
    {
        ThrowIfNotLevel(value, nameof(value));
        return Endpoint.SendAsync(new BasicSet { Value = value }, cancellationToken);
    }
}
