using HomeBlaze.Energy.Loads.Setpoints;

namespace HomeBlaze.Energy.Simulation.Execution.RealManager;

/// <summary>
/// What the real energy manager did in a step, for the house with a manager.
/// </summary>
/// <param name="modes">The mode of each load.</param>
/// <param name="isActive">Whether the manager controlled the loads, so that the cars follow the recording.</param>
/// <param name="recordedPowers">Power in W per load that was recorded.</param>
internal readonly ref struct ManagerStep(ReadOnlySpan<FlexibleLoadMode> modes, bool isActive, ReadOnlySpan<decimal> recordedPowers)
{
    /// <summary>
    /// The mode of each load, or empty to use the configured ones.
    /// </summary>
    public ReadOnlySpan<FlexibleLoadMode> Modes { get; } = modes;

    /// <summary>
    /// Whether the manager controlled the loads.
    /// </summary>
    public bool IsActive { get; } = isActive;

    /// <summary>
    /// Power in W per load that was recorded, or empty when it is not needed.
    /// </summary>
    public ReadOnlySpan<decimal> RecordedPowers { get; } = recordedPowers;
}
