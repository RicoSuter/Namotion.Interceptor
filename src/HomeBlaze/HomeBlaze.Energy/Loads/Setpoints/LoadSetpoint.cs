namespace HomeBlaze.Energy.Loads.Setpoints;

/// <summary>
/// The power a flexible load is asked to draw.
/// </summary>
/// <param name="Kind">What is asked of the load.</param>
/// <param name="Power">The power in W, only meaningful for <see cref="LoadSetpointKind.Power"/>, otherwise 0.</param>
internal readonly record struct LoadSetpoint(LoadSetpointKind Kind, decimal Power)
{
    /// <summary>Asks the load to draw nothing.</summary>
    public static LoadSetpoint Off => new(LoadSetpointKind.Off, 0);

    /// <summary>Lets the load run by itself.</summary>
    public static LoadSetpoint Normal => new(LoadSetpointKind.Normal, 0);

    /// <summary>Asks the load to draw the given power in W, which must be above 0.</summary>
    public static LoadSetpoint OfPower(decimal power)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(power, 0m);
        return new LoadSetpoint(LoadSetpointKind.Power, power);
    }
}
