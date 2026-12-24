namespace HomeBlaze.Energy.Site.Reading.Meters;

/// <summary>
/// Finds a change of the power of all loads together that the grid meters and batteries should have shown, but have not.
/// </summary>
/// <remarks>It remembers what it has seen, so it must see every cycle.</remarks>
internal sealed class LoadChangeRule
{
    // Enough to stand out from the rounding of a meter.
    private const decimal MinimumChange = 1000m;

    // How long the meters must have reported since the loads did. Also enough for ones that are only polled every minute.
    private static readonly TimeSpan ReactionTime = TimeSpan.FromMinutes(1);

    private readonly Dictionary<string, FollowedLoad> _loads = new(StringComparer.Ordinal);

    // When a meter or battery was last seen to change.
    private DateTimeOffset _metersChangedAt;

    // When the reading was requested that made the change large enough.
    private DateTimeOffset? _loadsChangedAt;

    /// <summary>
    /// Takes the next readings.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="readings">The readings of all loads by name.</param>
    /// <param name="haveMetersChanged">Whether a grid meter or a battery has changed its power since the last cycle.</param>
    /// <param name="confirmedAt">When all grid meters have reported last, or null when one is missing.</param>
    /// <returns>The change in W since shortly after the last change of a meter, or null while there is none of at least 1 kW.</returns>
    public decimal? FindChange(
        DateTimeOffset now, IReadOnlyDictionary<string, LoadPowerReading> readings, bool haveMetersChanged, DateTimeOffset? confirmedAt)
    {
        // A time after now is from before the clock was set back.
        if (haveMetersChanged || _metersChangedAt > now)
        {
            _metersChangedAt = now;
            ForgetReferences();
        }

        foreach (var (name, reading) in readings)
        {
            // Without a new reading the last one stays, because a load has none for a while after each command.
            var load = GetLoad(name);
            if (reading is { Power: { } power, ReadAt: { } readAt } && load.Last?.ReadAt != readAt)
            {
                Follow(load, new LoadPower(power, readAt), readings);
            }
        }

        return _loadsChangedAt is { } changedAt && confirmedAt >= changedAt + ReactionTime && GetReported(readings).All(load => load.Last?.ReadAt >= changedAt)
            ? GetChange(readings)
            : null;
    }

    private void Follow(FollowedLoad load, LoadPower power, IReadOnlyDictionary<string, LoadPowerReading> readings)
    {
        // The reference of another load can already be from after a change that made up for this one. Then the references are not of the same moment.
        if (load.Last is { } last && Math.Abs(power.Power - last.Power) >= MinimumChange
            && GetReported(readings).Any(other => other != load && !(other.Reference?.ReadAt <= last.ReadAt)))
        {
            ForgetReferences();
        }

        load.Last = power;
        if (load.Reference is null && power.ReadAt >= _metersChangedAt + ReactionTime)
        {
            load.Reference = power;
        }

        _loadsChangedAt = Math.Abs(GetChange(readings)) >= MinimumChange ? _loadsChangedAt ?? power.ReadAt : null;
    }

    private void ForgetReferences()
    {
        _loadsChangedAt = null;
        foreach (var load in _loads.Values)
        {
            load.Reference = null;
        }
    }

    private FollowedLoad GetLoad(string name)
    {
        if (!_loads.TryGetValue(name, out var load))
        {
            _loads[name] = load = new FollowedLoad();
        }

        return load;
    }

    // Another load can have made up for a change, and its charger is polled later, so all are waited for. Not for one that is missing for long.
    private IEnumerable<FollowedLoad> GetReported(IReadOnlyDictionary<string, LoadPowerReading> readings) =>
        readings.Where(reading => reading.Value.Missing is null).Select(reading => GetLoad(reading.Key));

    private decimal GetChange(IReadOnlyDictionary<string, LoadPowerReading> readings) =>
        readings.Keys.Select(GetLoad).Sum(load => load.Reference is { } reference ? load.Last!.Power - reference.Power : 0m);

    private sealed class FollowedLoad
    {
        public LoadPower? Last { get; set; }

        /// <summary>The first power that was read long enough after the last change of a meter, so that the meter shows it.</summary>
        public LoadPower? Reference { get; set; }
    }

    private sealed record LoadPower(decimal Power, DateTimeOffset ReadAt);
}
