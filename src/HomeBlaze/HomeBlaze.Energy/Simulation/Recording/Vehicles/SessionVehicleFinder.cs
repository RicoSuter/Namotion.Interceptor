using HomeBlaze.Energy.Simulation.Recording.Sources;

namespace HomeBlaze.Energy.Simulation.Recording.Vehicles;

/// <summary>
/// Finds out which car was plugged in during a session from what the cars have recorded about their plug. A car is only at one charger at a time, so one that
/// has proven that it is in a session does not count in the others at the same time.
/// </summary>
/// <param name="series">Reads the history, in the steps of the chargers.</param>
/// <param name="end">The end of the timeline. Nothing after it is read.</param>
/// <param name="vehicles">The cars of all chargers.</param>
/// <param name="sessions">
/// The sessions of all chargers. One that does not overlap another one changes nothing for it, because it can be missing in another read.
/// </param>
internal sealed class SessionVehicleFinder(
    RecordedSeries series, DateTimeOffset end, IReadOnlyList<RecordedVehicle> vehicles, IReadOnlyList<FindableSession> sessions)
{
    private readonly Dictionary<string, bool[]> _states = new(StringComparer.Ordinal);

    // By the path of their plug, because a car can have another name at every charger.
    private Dictionary<ChargingSession, HashSet<string>>? _provenVehicles;

    /// <summary>
    /// Finds the car of a session.
    /// </summary>
    /// <param name="session">One of the sessions.</param>
    /// <param name="chargingPower">The charging power in W per step of its charger.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The car, or null when it is not clear which one it was. A single one counts unless it was at another charger.</returns>
    public async Task<RecordedVehicle?> FindAsync(ChargingSession session, double[] chargingPower, CancellationToken cancellationToken)
    {
        var proven = _provenVehicles ??= await FindProvenVehiclesAsync(cancellationToken).ConfigureAwait(false);
        var candidates = await FindCandidatesAsync(session, proven, cancellationToken).ConfigureAwait(false);
        var own = proven.GetValueOrDefault(session);
        return (candidates, candidates.Where(vehicle => own?.Contains(vehicle.IsPluggedInPath) == true).ToArray()) switch
        {
            ([], _) => null,
            ([var single], _) => single,
            (_, [var single]) => single,
            _ => await FindByTimeAsync(session, candidates, chargingPower, proven, cancellationToken).ConfigureAwait(false)
        };
    }

    // Without the cars that are in another session, or have said that they were unplugged while this one went on.
    private async Task<RecordedVehicle[]> FindCandidatesAsync(
        ChargingSession session, Dictionary<ChargingSession, HashSet<string>> proven, CancellationToken cancellationToken)
    {
        var own = proven.GetValueOrDefault(session) ?? [];
        var all = GetVehicles(session);
        var candidates = new List<RecordedVehicle>();
        foreach (var vehicle in all)
        {
            var path = vehicle.IsPluggedInPath;
            var isElsewhere = !own.Contains(path) && proven.Any(other => other.Value.Contains(path) && IsOtherAtTheSameTime(other.Key, session));

            // A single car always counts, because there is no other one that it could be.
            if (!isElsewhere && (all.Length == 1 || !PlugReports.HasLeft(await GetStatesAsync(path, cancellationToken).ConfigureAwait(false), GetRange(session), series.Step)))
            {
                candidates.Add(vehicle);
            }
        }

        return [.. candidates];
    }

    // The plug state of a car is recorded when it arrives, which can be much later than the plug in. So it only counts over the whole session.
    private async Task<RecordedVehicle?> FindByTimeAsync(
        ChargingSession session, RecordedVehicle[] candidates, double[] chargingPower, Dictionary<ChargingSession, HashSet<string>> proven,
        CancellationToken cancellationToken)
    {
        var sessionSteps = GetSteps(session);
        var pluggedIn = await FindTrueForHalfAsync(candidates, vehicle => vehicle.IsPluggedInPath, sessionSteps, cancellationToken).ConfigureAwait(false);
        var match = pluggedIn is [var single] ? single : null;
        if (match is null)
        {
            // Only then, because a car can also charge somewhere else.
            var chargingSteps = Array.FindAll(sessionSteps, index => chargingPower[index] >= BaseLoadCalculator.MinimumPowerChange);
            var charging = await FindTrueForHalfAsync(
                pluggedIn.Length > 0 ? pluggedIn : candidates, vehicle => vehicle.IsChargingPath, chargingSteps, cancellationToken).ConfigureAwait(false);
            match = charging is [var only] ? only : null;
        }

        return match is not null && await IsOnlyHereAsync(session, match, proven, cancellationToken).ConfigureAwait(false) ? match : null;
    }

    // A car that was unplugged in between can have been somewhere else, and one whose reports fit to another charger as well would count at both.
    private async Task<bool> IsOnlyHereAsync(
        ChargingSession session, RecordedVehicle vehicle, Dictionary<ChargingSession, HashSet<string>> proven, CancellationToken cancellationToken)
    {
        var states = await GetStatesAsync(vehicle.IsPluggedInPath, cancellationToken).ConfigureAwait(false);
        var pluggedInSteps = Array.FindAll(GetSteps(session), index => states[index]);
        return (pluggedInSteps.Length == 0 || !PlugReports.HasGap(states, pluggedInSteps[0]..GetRange(session).End, series.Step))
            && !GetOthersAtTheSameTime(session, vehicle.IsPluggedInPath).Any(other => !proven.ContainsKey(other.Session)
            && !PlugReports.HasLeft(states, GetRange(other.Session), series.Step)
            && PlugReports.IsTrueForHalf(states, GetSteps(other.Session)));
    }

    private async Task<RecordedVehicle[]> FindTrueForHalfAsync(
        RecordedVehicle[] candidates, Func<RecordedVehicle, string> getPath, int[] steps, CancellationToken cancellationToken)
    {
        var matches = new List<RecordedVehicle>();
        foreach (var vehicle in candidates)
        {
            if (PlugReports.IsTrueForHalf(await GetStatesAsync(getPath(vehicle), cancellationToken).ConfigureAwait(false), steps))
            {
                matches.Add(vehicle);
            }
        }

        return [.. matches];
    }

    private async Task<Dictionary<ChargingSession, HashSet<string>>> FindProvenVehiclesAsync(CancellationToken cancellationToken)
    {
        var proven = new Dictionary<ChargingSession, HashSet<string>>(ReferenceEqualityComparer.Instance);

        // With cars at a single charger there is nothing to tell apart. Not by the sessions, because another read can have fewer of them.
        if (vehicles.Select(vehicle => vehicle.LoadId).Distinct(StringComparer.Ordinal).Skip(1).Any())
        {
            foreach (var path in vehicles.Select(vehicle => vehicle.IsPluggedInPath).Distinct(StringComparer.Ordinal))
            {
                var states = await GetStatesAsync(path, cancellationToken).ConfigureAwait(false);
                foreach (var session in sessions.Where(session => HasVehicle(session.Session, path) && IsProven(states, session, path)))
                {
                    proven.TryAdd(session.Session, new HashSet<string>(StringComparer.Ordinal));
                    proven[session.Session].Add(path);
                }
            }
        }

        return proven;
    }

    // Only sessions at chargers with this car can be meant.
    private bool IsProven(bool[] states, FindableSession session, string path)
    {
        var range = GetRange(session.Session);
        var others = GetOthersAtTheSameTime(session.Session, path).ToArray();
        if (session.WasPluggedInBefore && states[range.Start.Value])
        {
            return !Array.Exists(others, other => other.IsOpen(session.Session.PluggedInAt)) && !PlugReports.HasGap(states, range, series.Step);
        }

        var first = Math.Max(0, GetIndex(session.Session.PluggedInAt - session.Tolerance));
        var plugIns = Enumerable.Range(first, Math.Max(0, range.End.Value - first)).Where(index => PlugReports.IsBeginning(states, index, series.Step)).ToArray();
        return Array.Exists(plugIns, index => IsMeant(session, others, series.Start + index * series.Step))
            && !PlugReports.HasGap(states, plugIns[0]..range.End, series.Step);
    }

    // Soon after a plug in it is the report of this one, whatever else is open. Later it can be the late report of any of them.
    private static bool IsMeant(FindableSession session, FindableSession[] others, DateTimeOffset time) => session.HasJustBegun(time)
        ? !Array.Exists(others, other => other.HasJustBegun(time))
        : !Array.Exists(others, other => other.IsOpen(time));

    private IEnumerable<FindableSession> GetOthersAtTheSameTime(ChargingSession session, string path) =>
        sessions.Where(other => IsOtherAtTheSameTime(other.Session, session) && HasVehicle(other.Session, path));

    private static bool IsOtherAtTheSameTime(ChargingSession first, ChargingSession second) =>
        !ReferenceEquals(first, second) && !(first.UnpluggedAt <= second.PluggedInAt) && !(second.UnpluggedAt <= first.PluggedInAt);

    private RecordedVehicle[] GetVehicles(ChargingSession session) => [.. vehicles.Where(vehicle => vehicle.LoadId == session.LoadId)];

    private bool HasVehicle(ChargingSession session, string path) =>
        vehicles.Any(vehicle => vehicle.LoadId == session.LoadId && vehicle.IsPluggedInPath == path);

    private async Task<bool[]> GetStatesAsync(string path, CancellationToken cancellationToken)
    {
        if (!_states.TryGetValue(path, out var states))
        {
            (states, _) = await series.ReadLastKnownStateAsync(path, cancellationToken).ConfigureAwait(false);
            _states[path] = states;
        }

        return states;
    }

    private int[] GetSteps(ChargingSession session)
    {
        var range = GetRange(session);
        return [.. Enumerable.Range(range.Start.Value, range.End.Value - range.Start.Value)];
    }

    private Range GetRange(ChargingSession session) => GetIndex(session.PluggedInAt)..GetIndex(session.UnpluggedAt ?? end);

    private int GetIndex(DateTimeOffset time) => (int)((time - series.Start) / series.Step);
}
