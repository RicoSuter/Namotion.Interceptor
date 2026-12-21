namespace Namotion.ZWave.CommandClasses;

/// <summary>Multilevel Switch of an endpoint.</summary>
public sealed class SwitchMultilevelApi : ZWaveCommandClassApi
{
    internal SwitchMultilevelApi(ZWaveEndpoint endpoint)
        : base(endpoint, ZWaveCommandClassId.SwitchMultilevel)
    {
    }

    /// <summary>Gets the switch type the interview read (version 3), or null.</summary>
    public SwitchMultilevelSupportedReport? Supported => Endpoint.GetCapabilityReport<SwitchMultilevelSupportedReport>();

    /// <summary>Reads the level.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SwitchMultilevelReport> GetAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SwitchMultilevelReport>(new SwitchMultilevelGet(), cancellationToken: cancellationToken);

    /// <summary>
    /// Sets the level: 0 to 99, or 0xFF for on at the last level. The <paramref name="duration"/> is sent from version 2.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="level"/> is neither 0 to 99 nor 0xFF; thrown before anything is queued.</exception>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task SetAsync(byte level, byte? duration = null, CancellationToken cancellationToken = default)
    {
        ThrowIfNotLevel(level, nameof(level));
        return Endpoint.SendAsync(new SwitchMultilevelSet { Value = level, Duration = duration }, cancellationToken);
    }

    /// <summary>
    /// Starts changing the level up or down, from <paramref name="startLevel"/> (0 to 99, or 0xFF) or, without one, from
    /// the current level.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="startLevel"/> is neither 0 to 99 nor 0xFF; thrown before anything is queued.</exception>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task StartLevelChangeAsync(bool up, byte? startLevel = null, CancellationToken cancellationToken = default)
    {
        if (startLevel is { } level)
        {
            ThrowIfNotLevel(level, nameof(startLevel));
        }

        return Endpoint.SendAsync(new SwitchMultilevelStartLevelChange
        {
            IncDec = SwitchMultilevelIncDec.None,
            IgnoreStartLevel = startLevel is null,
            UpDown = up ? SwitchMultilevelUpDown.Up : SwitchMultilevelUpDown.Down,
            StartLevel = startLevel ?? 0
        }, cancellationToken);
    }

    /// <summary>Stops a level change.</summary>
    /// <inheritdoc cref="ZWaveEndpoint.SendAsync" path="/exception"/>
    public Task StopLevelChangeAsync(CancellationToken cancellationToken = default) =>
        Endpoint.SendAsync(new SwitchMultilevelStopLevelChange(), cancellationToken);

    /// <summary>Reads the switch type (version 3).</summary>
    /// <inheritdoc cref="ZWaveEndpoint.GetAsync{TReport}" path="/exception"/>
    public Task<SwitchMultilevelSupportedReport> GetSupportedAsync(CancellationToken cancellationToken = default) =>
        Endpoint.GetAsync<SwitchMultilevelSupportedReport>(new SwitchMultilevelSupportedGet(), cancellationToken: cancellationToken);
}
