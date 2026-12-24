using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Simulation;

namespace HomeBlaze.Energy.Results.Publishing;

/// <summary>
/// Shows the results of a simulation as the state of its energy manager.
/// </summary>
internal static class ResultsPublisher
{
    /// <summary>
    /// Shows the results. Without a covered step there are none, only the simulated time, because values of 0 would look like a result.
    /// </summary>
    /// <param name="manager">The manager.</param>
    /// <param name="update">The results.</param>
    public static void Publish(EnergyManager manager, SimulationUpdate update)
    {
        var results = update.Results;
        var coveredDays = results.CoveredShare * (decimal)(results.To - results.From).TotalDays;
        if (results.CoveredShare == 0m)
        {
            ClearResults(manager);
        }
        else
        {
            manager.Comparison = results;
            manager.Saving = ResultRounding.RoundMoney(results.Saving);
            PublishLoads(manager, update);
        }

        // Also without results, for example when a meter is missing, because the control needs the level of the car.
        PublishVehicles(manager, update);

        manager.CoveredDays = decimal.Round(coveredDays, 2);
        manager.CoveredShare = ResultRounding.RoundShare(results.CoveredShare);
        manager.SimulatedFrom = results.From;
        manager.SimulatedUntil = results.To;
    }

    /// <summary>
    /// Shows what the cars have reported since, also when there are no new results.
    /// </summary>
    public static void PublishVehicles(EnergyManager manager)
    {
        foreach (var load in manager.Loads.Values)
        {
            (load as ChargerLoad)?.VehicleTracker.Publish();
        }
    }

    /// <summary>
    /// Removes everything that a simulation has shown.
    /// </summary>
    public static void Clear(EnergyManager manager)
    {
        ClearResults(manager);
        manager.CoveredDays = manager.CoveredShare = manager.Progress = null;
        manager.SimulatedFrom = manager.SimulatedUntil = null;
        foreach (var load in manager.Loads.Values)
        {
            (load as ChargerLoad)?.VehicleTracker.ForgetRecorded();
        }
    }

    private static void ClearResults(EnergyManager manager)
    {
        manager.Comparison = null;
        manager.Saving = null;
        foreach (var load in manager.Loads.Values)
        {
            (load.SimulatedPower, load.SimulatedReason, load.SimulatedReasonUntil) = (null, null, null);
        }
    }

    private static void PublishVehicles(EnergyManager manager, SimulationUpdate update)
    {
        foreach (var (name, load) in manager.Loads)
        {
            (load as ChargerLoad)?.VehicleTracker.SetRecorded(update.OpenSessions.FirstOrDefault(session => session.Session.LoadId == name), update.Results.To);
        }
    }

    // Without a covered step in the last timeline there is no status, and the last one stays.
    private static void PublishLoads(EnergyManager manager, SimulationUpdate update)
    {
        var loads = manager.Loads;
        foreach (var status in update.Loads)
        {
            if (loads.TryGetValue(status.LoadId, out var load) && load is not null)
            {
                load.SimulatedPower = ResultRounding.RoundEnergy(status.Power);
                load.SimulatedReason = status.Reason.Kind;
                load.SimulatedReasonUntil = status.Reason.Until;
            }
        }
    }
}
