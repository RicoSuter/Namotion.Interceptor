using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Allocation.Inputs;

/// <summary>
/// The last setpoint and the timers of one load, carried from cycle to cycle so that the allocation stays a pure function.
/// A new load starts with an empty state, so it counts as off: one with <see cref="LoadInput.FollowsSurplus"/> that already runs is switched off
/// and waits for its start delay, except with <see cref="WhenNoSurplus.Minimum"/>. To let it run on instead, for example after a restart of the
/// caller, pass a state with <see cref="LoadSetpoint.Normal"/> as <see cref="Setpoint"/>.
/// </summary>
internal sealed record LoadState
{
    /// <summary>The setpoint of the last cycle.</summary>
    public LoadSetpoint Setpoint { get; init; }

    /// <summary>When the load was last switched on or off, or null when it was not switched since it got ready.</summary>
    public DateTimeOffset? SwitchedAt { get; init; }

    /// <summary>When the setpoint last changed, also by switching on or off.</summary>
    public DateTimeOffset? ChangedAt { get; init; }

    /// <summary>
    /// Since when something covers the minimum power of a waiting load and its circuits have room for it without interruption, otherwise null.
    /// </summary>
    public DateTimeOffset? SurplusSince { get; init; }

    /// <summary>Since when nothing covers the minimum power of a running load, or null while it is covered.</summary>
    public DateTimeOffset? DeficitSince { get; init; }

    /// <summary>Since when the load is ready and its power model is known, or null while it is not.</summary>
    public DateTimeOffset? ReadySince { get; init; }

    /// <summary>
    /// What a load that draws less than it gets draws, in W, or null when the load counts with its setpoint. The load only takes this from
    /// the surplus, until it draws what its setpoint allows or goes off. It follows the measured power, but stays while the power is unknown
    /// and while a setpoint below it holds the load back.
    /// A load that draws less than <see cref="LoadOptions.ChangeThreshold"/> is full: it gets its minimum power at once, whatever the change
    /// interval is, and it stays known as full while it is off because of the surplus or a circuit. It then counts with this draw again from
    /// the cycle in which it starts. That ends when the load is not ready or its mode is Off.
    /// Without <see cref="LoadInput.FollowsSurplus"/> only the draw of a full load is kept. It then only counts in circuits whose limit the
    /// devices keep.
    /// </summary>
    public decimal? MeasuredDraw { get; init; }

    /// <summary>
    /// Since when the load draws less than its setpoint before it counts with its <see cref="MeasuredDraw"/>, otherwise null.
    /// Also starts when the load is switched on, unless it is already known as full. Without <see cref="LoadInput.FollowsSurplus"/>, since when
    /// it draws less than the change threshold.
    /// </summary>
    public DateTimeOffset? DrawsLessSince { get; init; }

    /// <summary>
    /// Whether a circuit without room switched off a load without <see cref="LoadInput.FollowsSurplus"/>. The load then stays off at least for
    /// its minimum off time, otherwise it starts at once. False again when the load runs or when its mode changes to Off or Optimize.
    /// </summary>
    public bool IsStoppedByCircuit { get; init; }

    /// <summary>
    /// The last cycle in which <see cref="SurplusSince"/> and <see cref="DeficitSince"/> stood still because a load settled, or null when they run.
    /// </summary>
    public DateTimeOffset? DelaysHeldAt { get; init; }

    /// <summary>Whether the last setpoint let the load run. Normal counts, so a load that leaves it is not cut off at once.</summary>
    internal bool IsRunning => Setpoint.Kind != LoadSetpointKind.Off;

    /// <summary>The state at the start of a cycle of a ready load. A timer after <paramref name="now"/> restarts, because the clock was set back.</summary>
    internal LoadState BeginCycle(DateTimeOffset now)
    {
        var heldTime = now - (NotAfter(DelaysHeldAt, now) ?? now);
        return this with
        {
            SwitchedAt = NotAfter(SwitchedAt, now),
            ChangedAt = NotAfter(ChangedAt, now),
            SurplusSince = NotAfter(SurplusSince + heldTime, now),
            DeficitSince = NotAfter(DeficitSince + heldTime, now),
            DrawsLessSince = NotAfter(DrawsLessSince, now),
            ReadySince = NotAfter(ReadySince, now) ?? now,
            DelaysHeldAt = null
        };
    }

    /// <summary>The state of a load that counts with its setpoint, whatever it drew before.</summary>
    internal LoadState WithoutDraw() => this with { MeasuredDraw = null, DrawsLessSince = null };

    /// <summary>The state of a load without <see cref="LoadInput.FollowsSurplus"/>, whatever it got from the surplus before.</summary>
    internal LoadState WithoutSurplus() => this with { SurplusSince = null, DeficitSince = null };

    /// <summary>The state after the load got a setpoint. An unchanged setpoint leaves the timers as they are.</summary>
    internal LoadState WithSetpoint(LoadSetpoint setpoint, DateTimeOffset now)
    {
        if (setpoint == Setpoint)
        {
            return this;
        }

        var state = this with { Setpoint = setpoint, ChangedAt = now };
        return state.IsRunning == IsRunning ? state : state with { SwitchedAt = now };
    }

    private static DateTimeOffset? NotAfter(DateTimeOffset? timer, DateTimeOffset now) => timer > now ? now : timer;
}
