using System.Collections.Immutable;
using HomeBlaze.Energy.Loads.Vehicles.Levels;
using HomeBlaze.Energy.Simulation.Recording.Sources;

namespace HomeBlaze.Energy.Simulation.Recording.Vehicles;

/// <summary>
/// Reads what cars have reported. It keeps the readings of the sessions that it has read last, so that reading an open one again only searches the new
/// ones. A car reports in the order in which it measures, so there are no others.
/// </summary>
/// <remarks>One read at a time, it is not thread-safe.</remarks>
internal sealed class VehicleReader
{
    // A device reports a wrong level now and then. One that only does that is not searched for its whole history.
    private const int MaximumWrongReadings = 10;

    private Dictionary<(string Path, DateTimeOffset From), ImmutableArray<VehicleReading>> _known = [];
    private Dictionary<(string Path, DateTimeOffset From), ImmutableArray<VehicleReading>> _next = [];

    /// <summary>
    /// Adds to sessions what their cars have reported.
    /// </summary>
    /// <param name="series">Reads the history.</param>
    /// <param name="vehicles">The cars of all chargers.</param>
    /// <param name="sessions">The sessions with their charger and its reporting delay.</param>
    /// <param name="end">The end of the timeline. Nothing after it is read.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The same sessions. Those of chargers without cars have not changed.</returns>
    public async Task<IReadOnlyList<ChargingSession>> ReadAsync(
        RecordedSeries series,
        IReadOnlyList<RecordedVehicle> vehicles,
        IReadOnlyList<(ChargingSession Session, SessionReader Charger, TimeSpan ReportingDelay)> sessions,
        DateTimeOffset end,
        CancellationToken cancellationToken)
    {
        // The sessions that the last read did not have are not needed anymore.
        (_known, _next) = (_next, []);
        var finder = new SessionVehicleFinder(series, end, vehicles, [.. sessions.Select(session =>
            new FindableSession(session.Session, session.ReportingDelay, session.Charger.WasPluggedInBefore(session.Session)))]);
        var complete = new List<ChargingSession>();
        foreach (var (session, charger, _) in sessions)
        {
            if (!vehicles.Any(vehicle => vehicle.LoadId == session.LoadId))
            {
                complete.Add(session);
                continue;
            }

            var energy = charger.GetRecordedEnergy(session);
            var vehicle = await finder.FindAsync(session, charger.ChargingPower, cancellationToken).ConfigureAwait(false);
            complete.Add(session with
            {
                RecordedEnergy = energy,
                Readings = vehicle is null
                    ? null
                    : await ReadAsync(series, vehicle, session, energy, session.UnpluggedAt ?? end, cancellationToken).ConfigureAwait(false)
            });
        }

        return complete;
    }

    private async Task<SessionReadings> ReadAsync(
        RecordedSeries series, RecordedVehicle vehicle, ChargingSession session, RecordedEnergy energy, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var levels = await ReadSinceAsync(series, vehicle.LevelPath, session.PluggedInAt, until, cancellationToken).ConfigureAwait(false);
        var limits = await ReadSinceAsync(series, vehicle.ChargeLimitPath, session.PluggedInAt, until, cancellationToken).ConfigureAwait(false);
        var limitAtPlugIn = await ReadLastAsync(series, vehicle.ChargeLimitPath, session.PluggedInAt, cancellationToken).ConfigureAwait(false);
        return new SessionReadings(
            vehicle.Name,
            await ReadLastAsync(series, vehicle.LevelPath, session.PluggedInAt, cancellationToken).ConfigureAwait(false),
            levels,
            limitAtPlugIn is null ? limits : [limitAtPlugIn, .. limits],
            levels.IsEmpty ? 0m : energy.GetUntil(levels[0].MeasuredAt),
            levels.IsEmpty ? energy.GetUntil(until) : energy.GetBetween(levels[^1].MeasuredAt, until),
            energy.GetUntil(until));
    }

    // One after the other backwards, because this also finds what the car has measured while nothing was recorded.
    private async Task<ImmutableArray<VehicleReading>> ReadSinceAsync(
        RecordedSeries series, string path, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        // An unplugging is only known some minutes later, so the last read can have gone beyond it.
        var known = _known.GetValueOrDefault((path, from), []).RemoveAll(reading => reading.MeasuredAt >= until);
        var knownUntil = known.IsEmpty ? from.AddTicks(-1) : known[^1].MeasuredAt;
        var readings = new List<VehicleReading>();
        var before = until;
        while (await ReadLastAsync(series, path, before, cancellationToken).ConfigureAwait(false) is { } reading && reading.MeasuredAt > knownUntil)
        {
            readings.Add(reading);
            before = reading.MeasuredAt;
        }

        readings.Reverse();
        return _next[(path, from)] = [.. known, .. readings];
    }

    // Skips what is no level from 0 to 1.
    private static async Task<VehicleReading?> ReadLastAsync(RecordedSeries series, string path, DateTimeOffset before, CancellationToken cancellationToken)
    {
        for (var count = 0; count <= MaximumWrongReadings; count++)
        {
            var sample = await series.FindLastSampleBeforeAsync(path, before, cancellationToken).ConfigureAwait(false);
            if (sample is null or { Number: >= 0d and <= 1d })
            {
                return sample is { Number: { } level } ? new VehicleReading((decimal)level, sample.Timestamp) : null;
            }

            before = sample.Timestamp;
        }

        return null;
    }
}
