using HomeBlaze.Energy.Allocation.Inputs;
using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Allocation.Decisions;

/// <summary>
/// What the allocation decided for one load.
/// </summary>
/// <param name="Id">The id of the load.</param>
/// <param name="Setpoint">The power the load is asked to draw.</param>
/// <param name="Reason">Why the load got its setpoint.</param>
/// <param name="State">The state to pass to the next allocation.</param>
internal sealed record LoadDecision(string Id, LoadSetpoint Setpoint, LoadReason Reason, LoadState State);
