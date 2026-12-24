using System.Runtime.CompilerServices;
using HomeBlaze.Energy.Site;

namespace HomeBlaze.Energy.Allocation.Inputs;

/// <summary>
/// The limits of an electrical circuit that loads are connected to. A load counts in its circuit and in all circuits above it.
/// The limits and the unmanaged power must not be below 0.
/// </summary>
/// <param name="Name">The name that loads and child circuits refer to, unique within one allocation.</param>
/// <param name="Parent">The name of the circuit that supplies this one, or null.</param>
/// <param name="MaximumPower">The most the circuit may carry in W, or null without a limit.</param>
/// <param name="MaximumCurrent">
/// The most one phase of the circuit may carry in A, or null without a limit. All loads count on the same phases with the
/// <see cref="PhaseVoltage"/>, so a one-phase load takes three times the current of a three-phase load with the same power.
/// </param>
/// <param name="IsEnforcedByDevices">
/// Whether the devices keep the limit themselves. Then only loads with <see cref="LoadInput.FollowsSurplus"/> stay within it, and a load that
/// draws less than its setpoint counts with its draw instead of its setpoint. Without <see cref="LoadInput.FollowsSurplus"/> a load only does so
/// when it draws practically nothing.
/// </param>
/// <param name="UnmanagedPower">
/// The power in W that other consumers draw from this circuit, on three phases. Without what they draw from its child circuits, because that
/// already counts here as well.
/// </param>
internal sealed record CircuitInput(
    string Name,
    string? Parent,
    decimal? MaximumPower,
    decimal? MaximumCurrent,
    bool IsEnforcedByDevices,
    decimal UnmanagedPower)
{
    /// <summary>The voltage in V of a phase, with which <see cref="MaximumCurrent"/> is converted into a power, above 0.</summary>
    public decimal PhaseVoltage { get; init => field = ValidateVoltage(value); } = EnergySite.DefaultVoltage;

    /// <summary>The most the circuit may carry in W, or null without a limit.</summary>
    public decimal? MaximumPower { get; init => field = ValidateLimit(value); } = ValidateLimit(MaximumPower);

    /// <summary>The most one phase of the circuit may carry in A, or null without a limit.</summary>
    public decimal? MaximumCurrent { get; init => field = ValidateLimit(value); } = ValidateLimit(MaximumCurrent);

    /// <summary>The power in W that other consumers draw from this circuit.</summary>
    public decimal UnmanagedPower { get; init => field = ValidatePower(value); } = ValidatePower(UnmanagedPower);

    private static decimal? ValidateLimit(decimal? value, [CallerMemberName] string name = "") =>
        value is null or >= 0 ? value : throw new ArgumentOutOfRangeException(name, value, "The limit must not be below 0.");

    private static decimal ValidateVoltage(decimal value, [CallerMemberName] string name = "") =>
        value > 0 ? value : throw new ArgumentOutOfRangeException(name, value, "The voltage must be above 0.");

    private static decimal ValidatePower(decimal value, [CallerMemberName] string name = "") =>
        value >= 0 ? value : throw new ArgumentOutOfRangeException(name, value, "The unmanaged power must not be below 0.");
}
