using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.Recording;

namespace HomeBlaze.Energy.Simulation.Execution;

/// <summary>
/// Follows the sessions of one charger through the steps of a timeline. A charger can report its power before the plug in and after the
/// unplug, so this also assigns the recorded power to the session that has it in its <see cref="ChargingSession.Energy"/>.
/// </summary>
internal sealed class SessionTracker
{
    private readonly Queue<SessionAccumulator> _upcoming;
    private readonly TimeSpan _lateTime;
    private readonly TimeSpan _earlyTime;
    private readonly List<LoadStep> _earlySteps;
    private DateTimeOffset? _lateUntil;
    private SessionAccumulator? _last;

    /// <param name="sessions">The sessions of the charger in the order of their plug in.</param>
    /// <param name="reportingDelay">The reporting delay of the charger.</param>
    /// <param name="step">The length of a step.</param>
    /// <param name="state">The state at the start of the timeline.</param>
    public SessionTracker(IEnumerable<SessionAccumulator> sessions, TimeSpan reportingDelay, TimeSpan step, ChargerState state)
    {
        var delaySteps = SessionReader.GetDelaySteps(reportingDelay, step);
        _upcoming = new Queue<SessionAccumulator>(sessions);
        _earlyTime = delaySteps * step;
        _lateTime = SessionReader.GetLateSteps(delaySteps) * step;
        _lateUntil = state.LateUntil;
        _earlySteps = [.. state.EarlySteps];
    }

    /// <summary>
    /// The session whose car is plugged in.
    /// </summary>
    public SessionAccumulator? Current { get; private set; }

    /// <summary>
    /// The state to continue from while no car is plugged in.
    /// </summary>
    public ChargerState State => new(_lateUntil, [.. _earlySteps]);

    /// <summary>
    /// Ends the current session when its car is unplugged until now.
    /// </summary>
    /// <returns>The ended session, or null.</returns>
    public SessionAccumulator? EndSession(DateTimeOffset now)
    {
        if (Current is not { } ended || ended.Session.UnpluggedAt is not { } unpluggedAt || unpluggedAt > now)
        {
            return null;
        }

        Current = null;
        _last = ended;
        _lateUntil = unpluggedAt + _lateTime;
        return ended;
    }

    /// <summary>
    /// Starts the next session when its car is plugged in now.
    /// </summary>
    /// <returns>The started session, or null.</returns>
    public SessionAccumulator? StartSession(DateTimeOffset now)
    {
        if (!_upcoming.TryPeek(out var next) || next.Session.PluggedInAt > now)
        {
            return null;
        }

        Current = _upcoming.Dequeue();
        foreach (var step in _earlySteps)
        {
            if (step.Start >= now - _earlyTime)
            {
                Current[SimulationVariant.Real].Add(step);
            }
        }

        _earlySteps.Clear();
        return Current;
    }

    /// <summary>
    /// Adds what the charger drew in a step to its session. Only recorded power can belong to a session whose car is not plugged in.
    /// </summary>
    public void AddStep(SimulationVariant variant, in LoadStep step)
    {
        if (Current is { } current)
        {
            current[variant].Add(step);
        }
        else if (variant == SimulationVariant.Real)
        {
            AddEarlyOrLateStep(step);
        }
    }

    private void AddEarlyOrLateStep(in LoadStep step)
    {
        if (step.Start < _lateUntil)
        {
            // Without a last session, an earlier run has already added this step to it.
            _last?[SimulationVariant.Real].Add(step);
        }
        else if (step.Power > 0m)
        {
            var oldest = step.Start - _earlyTime;
            _earlySteps.RemoveAll(early => early.Start < oldest);
            _earlySteps.Add(step);
        }
    }
}
