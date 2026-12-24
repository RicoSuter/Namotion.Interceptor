using System.Collections.Immutable;
using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Results.Accumulation;
using HomeBlaze.Energy.Simulation.House;
using HomeBlaze.History.Abstractions;

namespace HomeBlaze.Energy.Results.Profiles;

/// <summary>
/// Sums up the steps of a local day for its <see cref="DayProfile"/>.
/// </summary>
internal sealed class DayProfileAccumulator
{
    // The values of an interval: the shared ones, and then for every variant the ones of its house and the power of all loads.
    private const int PvPowerIndex = 0;
    private const int BaseLoadIndex = 1;
    private const int SharedValueCount = 2;

    private static readonly int VariantCount = Enum.GetValues<SimulationVariant>().Length;

    // Within the values of a variant.
    private const int BatteryLevelOffset = 0;
    private const int HouseValueCount = 1;

    private readonly ImmutableArray<string> _loadIds;
    private readonly DateTimeOffset _start;
    private readonly List<ProfileInterval> _intervals;

    // Per variant and load.
    private readonly LoadPeriodRecorder[] _periods;

    /// <param name="date">The day.</param>
    /// <param name="now">Start of the first step.</param>
    /// <param name="loadIds">The identifiers of the loads.</param>
    public DayProfileAccumulator(DateOnly date, DateTimeOffset now, ImmutableArray<string> loadIds)
    {
        Date = date;
        _start = BucketAlignment.BucketStart(now, DayProfile.Interval);
        _loadIds = loadIds;
        _intervals = [];
        _periods = [.. Enumerable.Range(0, VariantCount * loadIds.Length).Select(_ => new LoadPeriodRecorder())];
    }

    private DayProfileAccumulator(DayProfileAccumulator other)
    {
        Date = other.Date;
        _start = other._start;
        _loadIds = other._loadIds;

        // Only the last interval goes on.
        _intervals = [.. other._intervals.SkipLast(1), .. other._intervals.TakeLast(1).Select(interval => interval.Clone())];
        _periods = [.. other._periods.Select(periods => periods.Clone())];
    }

    public DateOnly Date { get; }

    private int VariantValueCount => HouseValueCount + _loadIds.Length;

    public DayProfileAccumulator Clone() => new(this);

    /// <summary>
    /// Starts the interval of a step when it is a new one.
    /// </summary>
    public void StartStep(DateTimeOffset now)
    {
        if (now >= _start + _intervals.Count * DayProfile.Interval)
        {
            _intervals.Add(new ProfileInterval(SharedValueCount + VariantCount * VariantValueCount));
        }
    }

    /// <summary>
    /// Adds a covered step of a variant. Every covered step is added for all variants.
    /// </summary>
    public void AddStep(SimulationVariant variant, decimal baseLoad, in HouseStep flows, ReadOnlySpan<decimal> powers)
    {
        var interval = _intervals[^1];
        if (variant == SimulationVariant.Real)
        {
            interval.CountStep();
            interval.Add(PvPowerIndex, flows.PvPower);
            interval.Add(BaseLoadIndex, baseLoad);
        }

        var index = GetValueIndex(variant);
        interval.Add(index + BatteryLevelOffset, flows.BatteryLevel);
        for (var loadIndex = 0; loadIndex < powers.Length; loadIndex++)
        {
            interval.Add(index + HouseValueCount + loadIndex, powers[loadIndex]);
        }
    }

    /// <summary>
    /// Adds what a load drew in a covered step of a variant.
    /// </summary>
    /// <param name="variant">The variant.</param>
    /// <param name="loadIndex">The index of the load.</param>
    /// <param name="step">The step.</param>
    /// <param name="pluggedInAt">When the car was plugged in, or null without one.</param>
    /// <param name="reason">The reason of the manager, or null without one.</param>
    /// <param name="isManagerActive">Whether the manager really controls the loads.</param>
    public void AddLoadStep(
        SimulationVariant variant, int loadIndex, in LoadStep step, DateTimeOffset? pluggedInAt, LoadReasonKind? reason, bool isManagerActive) =>
        GetPeriods(variant, loadIndex).AddStep(step, pluggedInAt, reason, isManagerActive);

    public DayProfile CreateProfile() => new(
        Date,
        _start,
        GetAverages(PvPowerIndex),
        GetAverages(BaseLoadIndex),
        CreateVariant(SimulationVariant.Real),
        CreateVariant(SimulationVariant.WithoutManager),
        CreateVariant(SimulationVariant.WithManager));

    private VariantProfile CreateVariant(SimulationVariant variant)
    {
        var index = GetValueIndex(variant);
        return new VariantProfile(
            GetAverages(index + BatteryLevelOffset),
            [.. _loadIds.Select((loadId, loadIndex) => new LoadProfile(loadId, GetAverages(index + HouseValueCount + loadIndex), GetPeriods(variant, loadIndex).CreatePeriods()))]);
    }

    private int GetValueIndex(SimulationVariant variant) => SharedValueCount + (int)variant * VariantValueCount;

    private LoadPeriodRecorder GetPeriods(SimulationVariant variant, int loadIndex) => _periods[(int)variant * _loadIds.Length + loadIndex];

    private ImmutableArray<float> GetAverages(int index) => [.. _intervals.Select(interval => interval.GetAverage(index))];
}
