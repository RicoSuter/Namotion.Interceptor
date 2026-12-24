using HomeBlaze.Energy.Allocation.Decisions;
using HomeBlaze.Energy.Allocation.Inputs;

namespace HomeBlaze.Energy.Allocation;

/// <summary>
/// Whether a load runs in this cycle, before its power is decided.
/// </summary>
/// <param name="Runs">Whether the load runs, at least at its minimum power.</param>
/// <param name="Reason">Why the load runs or not.</param>
/// <param name="State">The state with updated delays, but still with the setpoint of the last cycle.</param>
internal readonly record struct LoadRunDecision(bool Runs, LoadReason Reason, LoadState State);
