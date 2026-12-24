using HomeBlaze.Energy.Loads;

namespace HomeBlaze.Energy.Blazor.Status;

/// <summary>The age of the results of an energy manager, which stand still while nothing is recorded or an update hangs.</summary>
internal static class ResultAge
{
    // The update every minute, and history stores that write in batches.
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Gets the age of results that are older than normal, otherwise null. The results always follow the present with the longest reporting delay
    /// of the loads.
    /// </summary>
    public static TimeSpan? GetOutdated(EnergyManager manager, DateTimeOffset now)
    {
        if (manager.SimulatedUntil is not { } until)
        {
            return null;
        }

        var reportingDelay = manager.Loads.Values.OfType<ChargerLoad>().Select(load => load.ReportingDelay).DefaultIfEmpty().Max();
        var age = now - until;
        return age > reportingDelay + Tolerance ? age : null;
    }
}
