namespace HomeBlaze.Energy.Loads.Setpoints;

/// <summary>
/// What a <see cref="LoadSetpoint"/> asks of a load.
/// </summary>
internal enum LoadSetpointKind
{
    /// <summary>The load draws nothing.</summary>
    Off,

    /// <summary>The load runs by itself, without being limited.</summary>
    Normal,

    /// <summary>The load draws the power of the setpoint.</summary>
    Power
}
