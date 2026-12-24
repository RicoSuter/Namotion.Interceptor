namespace HomeBlaze.Energy.Simulation.House;

/// <summary>
/// The energy of a load by source. The three parts add up to the energy of the load exactly.
/// </summary>
/// <param name="FromPv">Energy in Wh from the PV.</param>
/// <param name="FromBattery">Energy in Wh from the battery.</param>
/// <param name="FromGrid">Energy in Wh from the grid.</param>
public readonly record struct EnergySplit(decimal FromPv, decimal FromBattery, decimal FromGrid)
{
    /// <summary>
    /// Energy in Wh from all sources.
    /// </summary>
    public decimal Total => FromPv + FromBattery + FromGrid;
}
