using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.House;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// Sums up the steps of one <see cref="LoadPeriod"/>.
/// </summary>
internal sealed class LoadPeriodAccumulator
{
    private const decimal MaximumPowerChange = 0.1m;
    private const decimal MinimumPowerChange = 200m;

    private static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(5);

    private readonly DateTimeOffset _from;
    private readonly DateTimeOffset? _pluggedInAt;
    private readonly LoadReasonKind? _reason;
    private readonly bool _isManagerActive;
    private readonly bool _isCharging;
    private readonly decimal? _levelBefore;
    private DateTimeOffset _to;
    private int _stepCount;
    private decimal _lastPower;
    private decimal _minimumPower;
    private decimal _maximumPower;
    private decimal _energyFromPv;
    private decimal _energyFromBattery;
    private decimal _energyFromGrid;
    private decimal _pvCost;
    private decimal _gridCost;
    private decimal? _levelAfter;

    /// <param name="step">The first step, which is added.</param>
    /// <param name="pluggedInAt">When the car was plugged in, or null without one.</param>
    /// <param name="reason">The reason of the manager, or null without one.</param>
    /// <param name="isManagerActive">Whether the manager really controls the loads.</param>
    public LoadPeriodAccumulator(in LoadStep step, DateTimeOffset? pluggedInAt, LoadReasonKind? reason, bool isManagerActive)
    {
        _from = step.Start;
        _pluggedInAt = pluggedInAt;
        _reason = reason;
        _isManagerActive = isManagerActive;
        _isCharging = step.IsCharging;
        _levelBefore = step.LevelBefore;
        Add(step);
    }

    public LoadPeriodAccumulator Clone() => (LoadPeriodAccumulator)MemberwiseClone();

    /// <summary>
    /// Whether a step belongs to this period. Otherwise a new one begins with it.
    /// </summary>
    /// <param name="step">The step after the last one that was added.</param>
    /// <param name="pluggedInAt">When the car was plugged in, or null without one, as while a charger reports the power of a car that has just left.</param>
    /// <param name="reason">The reason of the manager, or null without one.</param>
    /// <param name="isManagerActive">Whether the manager really controls the loads.</param>
    public bool Contains(in LoadStep step, DateTimeOffset? pluggedInAt, LoadReasonKind? reason, bool isManagerActive)
    {
        // The real manager is not active all the time, and it can let a load run by itself.
        var hasOtherManager = isManagerActive != _isManagerActive || reason.HasValue != _reason.HasValue;
        if (step.IsCharging != _isCharging || step.Start - _to > DayProfile.Interval || IsOtherCar(pluggedInAt) || hasOtherManager)
        {
            return false;
        }

        return reason is { } kind ? !IsOtherReason(kind) : !IsOtherPower(step.Power);
    }

    public void Add(in LoadStep step)
    {
        // Not the first step, and the last one only when another one follows it.
        if (_stepCount >= 2)
        {
            _minimumPower = _stepCount == 2 ? _lastPower : Math.Min(_minimumPower, _lastPower);
            _maximumPower = _stepCount == 2 ? _lastPower : Math.Max(_maximumPower, _lastPower);
        }
        else
        {
            _minimumPower = _stepCount == 0 ? step.Power : Math.Min(_minimumPower, step.Power);
            _maximumPower = _stepCount == 0 ? step.Power : Math.Max(_maximumPower, step.Power);
        }

        _stepCount++;
        _lastPower = step.Power;
        _to = step.Start + step.Duration;
        _energyFromPv += step.Energy.FromPv;
        _energyFromBattery += step.Energy.FromBattery;
        _energyFromGrid += step.Energy.FromGrid;
        _pvCost += step.PvCost;
        _gridCost += step.GridCost;
        _levelAfter = step.LevelAfter;
    }

    public LoadPeriod CreatePeriod() => new(
        _from,
        _to,
        _reason,
        _minimumPower,
        _maximumPower,
        new EnergySplit(_energyFromPv, _energyFromBattery, _energyFromGrid),
        _pvCost,
        _gridCost)
    {
        LevelBefore = _levelBefore,
        LevelAfter = _levelAfter
    };

    private bool IsOtherCar(DateTimeOffset? pluggedInAt) => pluggedInAt is { } time && _pluggedInAt is { } current && time != current;

    // In unsteady sun, the delays to start and to stop begin and end nearly every minute.
    private bool IsOtherReason(LoadReasonKind reason) => reason switch
    {
        LoadReasonKind.StoppingSoon => !_isCharging,
        LoadReasonKind.StartingSoon => _reason is not (LoadReasonKind.StartingSoon or LoadReasonKind.WaitingForSurplus),
        _ => reason != _reason
    };

    // Measured values are never quite still, and a charging car needs a moment to reach its power.
    private bool IsOtherPower(decimal power)
    {
        if (!_isCharging || _to - _from < MinimumDuration)
        {
            return false;
        }

        var average = (_energyFromPv + _energyFromBattery + _energyFromGrid) * TimeSpan.TicksPerHour / (_to - _from).Ticks;
        return Math.Abs(power - average) > Math.Max(MinimumPowerChange, MaximumPowerChange * average);
    }
}
