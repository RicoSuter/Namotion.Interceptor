namespace HomeBlaze.Samples.Charging;

/// <summary>
/// Shares the current of a cable between chargers, as chargers with power sharing do it themselves.
/// </summary>
internal static class SharedCable
{
    /// <summary>
    /// Splits the current evenly between the charging cars. What a charger with a lower maximum leaves goes to the others.
    /// When it is too little to charge all of them with the lowest current, only the first ones charge and the others wait.
    /// </summary>
    /// <param name="cableCurrent">The most the cable carries per phase in A, or null when the chargers share none.</param>
    /// <param name="maximumCurrents">The maximum currents of the chargers with a car that charges, in the order in which the cars were plugged in.</param>
    /// <returns>The currents per phase in A in the same order.</returns>
    public static decimal[] GetCurrents(decimal? cableCurrent, IReadOnlyList<int> maximumCurrents)
    {
        if (cableCurrent is not { } remaining)
        {
            return [.. maximumCurrents.Select(current => (decimal)current)];
        }

        var currents = new decimal[maximumCurrents.Count];
        var count = (int)Math.Min(maximumCurrents.Count, remaining / SimulatedCharger.MinimumCurrent);

        // From the lowest maximum on, so that the rest of a charger is known before the ones that can use it get their share.
        foreach (var index in Enumerable.Range(0, count).OrderBy(index => maximumCurrents[index]))
        {
            currents[index] = Math.Min(maximumCurrents[index], remaining / count);
            remaining -= currents[index];
            count--;
        }

        return currents;
    }
}
