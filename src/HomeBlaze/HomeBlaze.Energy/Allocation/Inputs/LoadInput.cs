using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Allocation.Inputs;

/// <summary>
/// What the allocation needs to know about one load in one cycle.
/// </summary>
/// <param name="Id">Identifies the load, unique within one allocation.</param>
/// <param name="Mode">How the load takes part in the allocation.</param>
/// <param name="Priority">The rank of the load, the lowest number gets surplus first. Loads with the same number form a group that shares evenly.</param>
/// <param name="PowerModel">The powers the load can draw, or null while unknown, which makes the load not ready.</param>
/// <param name="IsReady">Whether the load can draw power now.</param>
/// <param name="FillLevel">How full the load is from 0 to 1, or null when unknown. Only decides which waiting load of a group starts first, and what the reason of a fast power is.</param>
/// <param name="Power">
/// The measured power in W, or null when unknown. Pass null also while the latest reading is older than the last change of the setpoint,
/// and never the setpoint instead: the load would seem to draw what it gets, and the next loads would be reduced by mistake.
/// </param>
/// <param name="RequestsFastPower">Whether the load needs its maximum power now, whatever the surplus. Only applies in mode Optimize.</param>
/// <param name="Options">The timing of the load.</param>
/// <param name="Allowance">How much in W a running load may draw from the grid on top of its share of the surplus, to reach its minimum power.</param>
/// <param name="Circuit">The name of the circuit the load is connected to, or null.</param>
/// <param name="State">The state of the last decision, or an empty state for a new load.</param>
internal sealed record LoadInput(
    string Id,
    FlexibleLoadMode Mode,
    int Priority,
    LoadPowerModel? PowerModel,
    bool IsReady,
    decimal? FillLevel,
    decimal? Power,
    bool RequestsFastPower,
    LoadOptions Options,
    decimal Allowance,
    string? Circuit,
    LoadState State)
{
    /// <summary>
    /// When the load counts as settled at the latest after a command, or null when a reading already shows what the command did. Until then the surplus
    /// is uncertain, so every load with <see cref="FollowsSurplus"/> keeps its setpoint and its delays for start and stop stand still. Only a circuit
    /// without room still reduces them. Only matters for a load with <see cref="FollowsSurplus"/>.
    /// </summary>
    public DateTimeOffset? SettlingUntil { get; init; }

    /// <summary>
    /// Whether the load gets its power from the surplus in this cycle: a load in mode Optimize that is ready, with a known power model, and does
    /// not request fast power. Independent of its last decision, so it is also true while the load waits, stops, is kept at its minimum or runs
    /// from the battery, and in the first cycle after another mode. Any other load that runs gets its maximum power, whatever the surplus.
    /// </summary>
    public bool FollowsSurplus =>
        this is { Mode: FlexibleLoadMode.Optimize, IsReady: true, PowerModel: not null, RequestsFastPower: false };
}
