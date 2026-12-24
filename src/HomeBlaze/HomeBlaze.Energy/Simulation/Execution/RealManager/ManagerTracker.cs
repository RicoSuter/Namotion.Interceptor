using HomeBlaze.Energy.Loads.Setpoints;
using HomeBlaze.Energy.Results.RealManager;
using HomeBlaze.Energy.Simulation.Recording;

namespace HomeBlaze.Energy.Simulation.Execution.RealManager;

/// <summary>
/// Follows through a timeline whether the real energy manager or another one was active and which modes the loads had. Where the history knows no value, the last known
/// one goes on, because neither changes by itself.
/// </summary>
internal sealed class ManagerTracker
{
    private readonly HouseTimeline _timeline;
    private readonly FlexibleLoadMode[] _defaultModes;
    private readonly FlexibleLoadMode?[] _modes;
    private readonly FlexibleLoadMode[] _currentModes;
    private readonly bool[] _isSteeredByOther;
    private readonly List<ActivePeriod> _periods;
    private bool _isPeriodOpen;

    /// <param name="options">The options of the simulation. The modes of its loads count as long as none was recorded.</param>
    /// <param name="timeline">The timeline.</param>
    /// <param name="state">The state at its start.</param>
    public ManagerTracker(SimulationOptions options, HouseTimeline timeline, ManagerState state)
    {
        _timeline = timeline;
        _defaultModes = [.. options.Loads.Select(load => load.Mode)];
        _currentModes = [.. _defaultModes];
        _modes = [.. state.Modes];
        _isSteeredByOther = [.. state.IsSteeredByOther];
        _periods = [.. state.Periods];
        _isPeriodOpen = state.IsPeriodOpen;
        IsActive = state.IsActive;
    }

    /// <summary>
    /// Whether the manager was active in the last step.
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// Whether another manager controlled at least one of the loads in the last step.
    /// </summary>
    public bool IsOtherActive => _isSteeredByOther.Contains(true);

    /// <summary>
    /// Whether another manager controlled each load in the last step.
    /// </summary>
    public ReadOnlySpan<bool> IsSteeredByOther => _isSteeredByOther;

    /// <summary>
    /// The mode of each load in the last step.
    /// </summary>
    public ReadOnlySpan<FlexibleLoadMode> Modes => _currentModes;

    /// <summary>
    /// The times until now in which the manager was active.
    /// </summary>
    public IReadOnlyCollection<ActivePeriod> Periods => _periods;

    /// <summary>
    /// The state to continue from. It does not change anymore.
    /// </summary>
    public ManagerState State => new(IsActive, _isPeriodOpen, [.. _isSteeredByOther], [.. _modes], [.. _periods]);

    /// <summary>
    /// Follows a step.
    /// </summary>
    /// <param name="index">The index of the step.</param>
    /// <param name="now">Start of the step.</param>
    /// <param name="isCovered">Whether the step is covered. The others belong to no period, but only end one when the host was down.</param>
    public void Step(int index, DateTimeOffset now, bool isCovered)
    {
        FollowLoads(index);
        if (!IsActive || (!isCovered && _timeline.IsControlling(index) is null))
        {
            // Nothing is known while the host is down, and the devices were given back before.
            _isPeriodOpen = false;
        }
        else if (isCovered)
        {
            AddToPeriod(now);
        }
    }

    private void FollowLoads(int index)
    {
        var isOtherKnown = false;
        for (var loadIndex = 0; loadIndex < _modes.Length; loadIndex++)
        {
            var isSteeredByOther = _timeline.IsSteeredByOther(loadIndex, index);
            isOtherKnown |= isSteeredByOther == true;
            _isSteeredByOther[loadIndex] = isSteeredByOther ?? _isSteeredByOther[loadIndex];
            _modes[loadIndex] = _timeline.GetMode(loadIndex, index) ?? _modes[loadIndex];
            _currentModes[loadIndex] = _modes[loadIndex] ?? _defaultModes[loadIndex];
        }

        // Both cannot be active at the same time, so the one that is known counts.
        IsActive = _timeline.IsControlling(index) ?? (IsActive && !isOtherKnown);
        if (IsActive)
        {
            Array.Clear(_isSteeredByOther);
        }
    }

    private void AddToPeriod(DateTimeOffset now)
    {
        var end = now + _timeline.Step;
        if (_isPeriodOpen)
        {
            _periods[^1] = _periods[^1] with { To = end };
        }
        else
        {
            _periods.Add(new ActivePeriod(now, end));
            _isPeriodOpen = true;
        }
    }
}
