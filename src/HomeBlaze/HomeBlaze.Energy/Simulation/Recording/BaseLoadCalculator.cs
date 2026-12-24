namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// Calculates the consumption of a house without its chargers, also while a charger still reports an old power.
/// </summary>
internal static class BaseLoadCalculator
{
    /// <summary>
    /// The smallest change of a charging power in W between two steps that counts.
    /// </summary>
    public const double MinimumPowerChange = 500d;

    // Bounds how old the base load gets that is held while the charging power changes all the time, and with it how far a read has to
    // look back.
    private const int MaximumHoldFactor = 5;

    /// <summary>
    /// The number of steps before a step that <see cref="Calculate"/> can need for its base load.
    /// </summary>
    /// <param name="longestDelaySteps">The longest reporting delay of the chargers in steps.</param>
    public static int GetMaximumHoldSteps(int longestDelaySteps) => MaximumHoldFactor * longestDelaySteps;

    /// <summary>
    /// Subtracts the charging power from the consumption. The house meter shows a change of the charging power at once and the charger
    /// up to its delay later, so the steps within this delay before a change and the step of the change get the base load of the last step
    /// before them. Without such a step, right after a gap, they are unknown, because the consumption can contain the whole car.
    /// </summary>
    /// <param name="consumption">The consumption in W per step including the chargers, NaN when unknown.</param>
    /// <param name="chargers">The chargers.</param>
    /// <returns>The base load in W per step, which can be below 0, NaN when unknown.</returns>
    public static double[] Calculate(double[] consumption, IReadOnlyCollection<SessionReader> chargers)
    {
        var baseLoad = (double[])consumption.Clone();
        var isUncertain = new bool[consumption.Length];
        foreach (var charger in chargers)
        {
            for (var index = 0; index < baseLoad.Length; index++)
            {
                baseLoad[index] -= charger.ChargingPower[index];
            }

            MarkUncertainSteps(charger.ReportedPower, charger.DelaySteps, isUncertain);
        }

        HoldLastCertainValue(baseLoad, isUncertain, GetMaximumHoldSteps(chargers.Select(charger => charger.DelaySteps).DefaultIfEmpty().Max()));
        return baseLoad;
    }

    private static void MarkUncertainSteps(double[] chargingPower, int delaySteps, bool[] isUncertain)
    {
        for (var index = 1; delaySteps > 0 && index < chargingPower.Length; index++)
        {
            if (Math.Abs(chargingPower[index] - chargingPower[index - 1]) >= MinimumPowerChange)
            {
                // Including the step of the change: it contains the old power for a part that is too small for a change of its own.
                var first = Math.Max(0, index - delaySteps);
                Array.Fill(isUncertain, true, first, index - first + 1);
            }
        }
    }

    private static void HoldLastCertainValue(double[] baseLoad, bool[] isUncertain, int maximumHoldSteps)
    {
        int? lastCertain = null;
        var lastUnknown = -1;
        for (var index = 0; index < baseLoad.Length; index++)
        {
            if (double.IsNaN(baseLoad[index]))
            {
                lastUnknown = index;
            }
            else if (!isUncertain[index])
            {
                lastCertain = index;
            }
            else if (lastCertain is { } certain && index - certain <= maximumHoldSteps)
            {
                baseLoad[index] = baseLoad[certain];
            }
            else if (index - lastUnknown <= maximumHoldSteps)
            {
                baseLoad[index] = double.NaN;
            }
        }
    }
}
