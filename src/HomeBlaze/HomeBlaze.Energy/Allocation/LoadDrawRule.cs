using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Decides whether a running load draws so little for so long that it counts with its measured draw instead of its setpoint.
/// </summary>
internal static class LoadDrawRule
{
    /// <summary>The state with the updated draw, from the measured power that belongs to the setpoint of the last cycle.</summary>
    public static LoadState Update(DateTimeOffset now, LoadInput load, LoadPowerModel model, LoadState state)
    {
        // A missing reading proves nothing, so the draw still counts and the delay goes on. While a load is off, its power says nothing
        // about what it will draw, so a full one stays full.
        if (load.Power is not { } power || !state.IsRunning)
        {
            return state;
        }

        // A load that comes from mode Normal could draw its maximum.
        var setpoint = state.Setpoint.Kind == LoadSetpointKind.Normal ? model.MaximumPower : state.Setpoint.Power;
        var threshold = GetThreshold(load, model);
        var isBelowSetpoint = power <= setpoint - threshold;
        return state.MeasuredDraw is { } draw
            ? UpdateDraw(state, setpoint, power, draw, threshold, isBelowSetpoint)
            : DetectDraw(now, load, state, power, isBelowSetpoint);
    }

    /// <summary>
    /// Like <see cref="Update"/> for a load without <see cref="LoadInput.FollowsSurplus"/>. Only one that draws practically nothing counts with its draw.
    /// One that draws a part may be held back by the devices of its circuit, and the others must still leave it the room.
    /// </summary>
    public static LoadState UpdateAtFixedPower(DateTimeOffset now, LoadInput load, LoadPowerModel model, LoadState state)
    {
        var threshold = GetThreshold(load, model);
        if (state.MeasuredDraw >= threshold)
        {
            // From mode Optimize, where also a load that draws a part counts with its draw.
            state = state.WithoutDraw();
        }

        if (load.Power is not { } power || !state.IsRunning)
        {
            return state;
        }

        var isIdle = power < threshold;
        return isIdle && state.MeasuredDraw is not null
            ? state with { MeasuredDraw = Math.Max(power, 0m) }
            : DetectDraw(now, load, state, power, isIdle);
    }

    /// <summary>
    /// The highest setpoint in W. A load that draws practically nothing stays at its minimum, so it takes little from the grid when it resumes.
    /// </summary>
    public static decimal GetMaximumPower(LoadInput load, LoadPowerModel model, LoadState state) =>
        IsFull(load, model, state) ? model.MinimumPower : model.MaximumPower;

    /// <summary>Whether the load is known to draw practically nothing.</summary>
    public static bool IsFull(LoadInput load, LoadPowerModel model, LoadState state) => state.MeasuredDraw < GetThreshold(load, model);

    /// <summary>
    /// How far in W a draw must be below the setpoint to count as less, and below which a load draws practically nothing. Never above half
    /// of the minimum power: a load that only gets its minimum, and draws slightly less than that, could otherwise never show that it wants more.
    /// </summary>
    private static decimal GetThreshold(LoadInput load, LoadPowerModel model) => Math.Min(load.Options.ChangeThreshold, model.MinimumPower / 2);

    private static LoadState DetectDraw(DateTimeOffset now, LoadInput load, LoadState state, decimal power, bool drawsLess)
    {
        if (!drawsLess)
        {
            return state.WithoutDraw();
        }

        var drawsLessSince = state.DrawsLessSince ?? now;
        return now < drawsLessSince + load.Options.StopDelay
            ? state with { DrawsLessSince = drawsLessSince }
            : state with { DrawsLessSince = null, MeasuredDraw = Math.Max(power, 0m) };
    }

    private static LoadState UpdateDraw(LoadState state, decimal setpoint, decimal power, decimal draw, decimal threshold, bool isBelowSetpoint)
    {
        if (!isBelowSetpoint)
        {
            // Only a setpoint clearly above the draw shows that the load wants more. At a lower one every load draws about its setpoint.
            if (setpoint >= draw + threshold)
            {
                return state.WithoutDraw();
            }

            if (setpoint < draw)
            {
                return state;
            }
        }

        return state with { MeasuredDraw = Math.Max(power, 0m) };
    }
}
