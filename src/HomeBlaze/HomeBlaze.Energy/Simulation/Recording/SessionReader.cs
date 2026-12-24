namespace HomeBlaze.Energy.Simulation.Recording;

/// <summary>
/// Finds the sessions of one charger and the charging power that belongs to them.
/// </summary>
internal sealed class SessionReader
{
    internal static readonly TimeSpan MinimumUnpluggedTime = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan MaximumPowerTime = TimeSpan.FromMinutes(15);

    private readonly string _loadId;
    private readonly DateTimeOffset _start;
    private readonly TimeSpan _step;
    private readonly bool[] _isPluggedIn;
    private readonly int _lateSteps;
    private readonly int _minimumUnpluggedSteps;

    /// <summary>
    /// Creates the reader of one charger.
    /// </summary>
    /// <param name="loadId">The identifier of the charger.</param>
    /// <param name="start">Start of the first step.</param>
    /// <param name="step">The length of a step.</param>
    /// <param name="isPluggedIn">The plug state at the end of every step.</param>
    /// <param name="recordedPower">The recorded charging power in W per step, NaN when unknown.</param>
    /// <param name="delaySteps">The reporting delay of the charger in steps.</param>
    public SessionReader(string loadId, DateTimeOffset start, TimeSpan step, bool[] isPluggedIn, double[] recordedPower, int delaySteps)
    {
        _loadId = loadId;
        _start = start;
        _step = step;
        _isPluggedIn = isPluggedIn;
        DelaySteps = delaySteps;
        _lateSteps = GetLateSteps(delaySteps);
        _minimumUnpluggedSteps = (int)Math.Ceiling(MinimumUnpluggedTime / step);

        // A charger that is offline while no car is there would otherwise leave hours without values.
        ReportedPower = [.. recordedPower.Select((power, index) => double.IsNaN(power) && !isPluggedIn[index] ? 0d : power)];
        ChargingPower = [.. ReportedPower.Select((power, index) => BelongsToSession(index) ? power : 0d)];
    }

    /// <summary>
    /// The reporting delay of the charger in steps.
    /// </summary>
    public int DelaySteps { get; }

    /// <summary>
    /// The charging power in W per step as the charger reported it. NaN when unknown, but 0 when no car was plugged in.
    /// </summary>
    public double[] ReportedPower { get; }

    /// <summary>
    /// The part of <see cref="ReportedPower"/> that belongs to a session, 0 for the rest.
    /// </summary>
    public double[] ChargingPower { get; }

    /// <summary>
    /// The recorded number of phases per step, NaN when unknown, or null when they are not used.
    /// </summary>
    public double[]? Phases { get; init; }

    /// <summary>
    /// The number of steps that a reporting delay takes at most.
    /// </summary>
    public static int GetDelaySteps(TimeSpan reportingDelay, TimeSpan step) => (int)Math.Ceiling(reportingDelay / step);

    /// <summary>
    /// The number of steps after an unplug whose power belongs to the session. At least one, because the car can have charged in the
    /// first part of the step in which it was unplugged.
    /// </summary>
    /// <param name="delaySteps">The reporting delay of the charger in steps.</param>
    public static int GetLateSteps(int delaySteps) => Math.Max(1, delaySteps);

    /// <summary>
    /// Reads the sessions of a range of steps. From the steps before it, a session that starts within the range gets the power that was
    /// reported before its plug in.
    /// </summary>
    /// <param name="first">The first step of the range.</param>
    /// <param name="end">The step after the range.</param>
    /// <param name="isCovered">Whether the energy of a step counts.</param>
    /// <param name="isHeldBack">Whether a car that draws a power in W in a step may be held back by an energy manager, or null without one.</param>
    public IEnumerable<ChargingSession> Read(int first, int end, Func<int, bool> isCovered, Func<int, double, bool>? isHeldBack = null)
    {
        var plugIn = FindPlugIn(first, end);
        while (plugIn < end)
        {
            var unplug = FindUnplug(plugIn, end);
            var nextPlugIn = FindPlugIn(unplug ?? end, end);
            yield return CreateSession(plugIn, unplug, nextPlugIn, isCovered, isHeldBack);
            plugIn = nextPlugIn;
        }
    }

    /// <summary>
    /// Gets the energy that the charger reported for a session, also in steps that are not covered.
    /// </summary>
    /// <param name="session">A session of this charger.</param>
    public RecordedEnergy GetRecordedEnergy(ChargingSession session)
    {
        var first = FindFirstReportedStep((int)((session.PluggedInAt - _start) / _step));
        return new RecordedEnergy(GetTime(first), _step, ChargingPower.Skip(first));
    }

    /// <summary>
    /// Whether the car of a session was already plugged in before the range that the session was read from.
    /// </summary>
    /// <param name="session">A session of this charger.</param>
    public bool WasPluggedInBefore(ChargingSession session) => (int)((session.PluggedInAt - _start) / _step) is > 0 and var index && _isPluggedIn[index - 1];

    private int FindPlugIn(int first, int end)
    {
        while (first < end && !_isPluggedIn[first])
        {
            first++;
        }

        return first;
    }

    // Null when the session can still continue or get late power after the end.
    private int? FindUnplug(int plugIn, int end)
    {
        var lastPluggedIn = plugIn;
        for (var index = plugIn + 1; index < end; index++)
        {
            var unpluggedSteps = index - lastPluggedIn - 1;
            if (_isPluggedIn[index])
            {
                if (unpluggedSteps >= _minimumUnpluggedSteps)
                {
                    return lastPluggedIn + 1;
                }

                lastPluggedIn = index;
            }
            else if (unpluggedSteps + 1 >= Math.Max(_minimumUnpluggedSteps, _lateSteps))
            {
                return lastPluggedIn + 1;
            }
        }

        return null;
    }

    private ChargingSession CreateSession(int plugIn, int? unplug, int nextPlugIn, Func<int, bool> isCovered, Func<int, double, bool>? isHeldBack)
    {
        var first = FindFirstReportedStep(plugIn);
        var end = Math.Min(nextPlugIn, unplug + _lateSteps ?? nextPlugIn);
        var steps = Enumerable.Range(first, end - first).Where(isCovered).ToArray();
        var chargingSteps = steps.Where(index => ChargingPower[index] >= BaseLoadCalculator.MinimumPowerChange).ToArray();
        var hasCharged = chargingSteps.Length > 0;
        var isCharging = hasCharged && unplug is null && chargingSteps[^1] == end - 1;

        var (maximumPower, isMaximumPowerKnown) = hasCharged ? FindMaximumPower(chargingSteps, isHeldBack) : (GetHighestAverage(steps), true);

        return new ChargingSession(
            _loadId,
            GetTime(plugIn),
            unplug is { } unplugStep ? GetTime(unplugStep) : null,
            steps.Sum(index => (decimal)ChargingPower[index]) * _step.Ticks / TimeSpan.TicksPerHour,
            maximumPower,
            hasCharged ? GetTime(chargingSteps[0]) : null,
            hasCharged && !isCharging ? GetTime(chargingSteps[^1] + 1) : null,
            GetCoveredShare(plugIn, unplug ?? end, isCovered))
        {
            Phases = GetPhases(chargingSteps),
            IsMaximumPowerKnown = isMaximumPowerKnown
        };
    }

    // Only a car that is not held back draws what it can.
    private (decimal Power, bool IsKnown) FindMaximumPower(int[] chargingSteps, Func<int, double, bool>? isHeldBack)
    {
        var power = GetMaximumChargingPower(chargingSteps);
        if (isHeldBack is null)
        {
            return (power, true);
        }

        var freeSteps = chargingSteps.Where(index => !isHeldBack(index, ChargingPower[index])).ToArray();
        var freePower = freeSteps.Length > 0 ? GetMaximumChargingPower(freeSteps) : 0m;
        return freePower >= power ? (freePower, true) : (power, false);
    }

    // Most of the steps decide, because the phases of the car before can still be there at the beginning.
    private int? GetPhases(int[] chargingSteps)
    {
        if (Phases is not { } phases)
        {
            return null;
        }

        return chargingSteps
            .Select(index => phases[index])
            .Where(value => value is 1d or 3d)
            .CountBy(value => (int)value)
            .OrderByDescending(entry => entry.Value)
            .ThenByDescending(entry => entry.Key)
            .Select(entry => (int?)entry.Key)
            .FirstOrDefault();
    }

    // The car can have charged in only a part of the steps where it starts and stops, so their average is too low.
    private decimal GetMaximumChargingPower(int[] steps)
    {
        var wholeSteps = steps
            .Where((step, index) => index > 0 && index < steps.Length - 1 && steps[index - 1] == step - 1 && steps[index + 1] == step + 1)
            .ToArray();

        return wholeSteps.Length > 0 ? GetHighestAverage(wholeSteps) : steps.Max(step => (decimal)ChargingPower[step]);
    }

    // Of a quarter of an hour, because a charger can report too much for a short time.
    private decimal GetHighestAverage(int[] steps)
    {
        var window = Math.Clamp((int)Math.Ceiling(MaximumPowerTime / _step), 1, Math.Max(1, steps.Length));
        var sum = 0m;
        var maximumSum = 0m;
        for (var index = 0; index < steps.Length; index++)
        {
            sum += (decimal)ChargingPower[steps[index]];
            if (index >= window)
            {
                sum -= (decimal)ChargingPower[steps[index - window]];
            }

            maximumSum = Math.Max(maximumSum, sum);
        }

        return maximumSum / window;
    }

    private static decimal GetCoveredShare(int plugIn, int end, Func<int, bool> isCovered) =>
        Enumerable.Range(plugIn, end - plugIn).Count(isCovered) / (decimal)(end - plugIn);

    // The charging power can be reported before the plug in, but what still belongs to the session before is not part of this one.
    private int FindFirstReportedStep(int plugIn)
    {
        var first = plugIn;
        while (first > 0 && plugIn - first < DelaySteps && !_isPluggedIn[first - 1] && !IsAfterUnplug(first - 1))
        {
            first--;
        }

        return first;
    }

    private bool BelongsToSession(int index) => _isPluggedIn[index] || IsAfterUnplug(index) || IsBeforePlugIn(index);

    private bool IsAfterUnplug(int index)
    {
        var first = Math.Max(0, index - _lateSteps);
        return _isPluggedIn.AsSpan(first, index - first).Contains(true);
    }

    private bool IsBeforePlugIn(int index) =>
        _isPluggedIn.AsSpan(index + 1, Math.Min(DelaySteps, _isPluggedIn.Length - index - 1)).Contains(true);

    private DateTimeOffset GetTime(int index) => _start + index * _step;
}
