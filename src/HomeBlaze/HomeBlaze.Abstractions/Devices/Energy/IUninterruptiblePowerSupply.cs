using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// State interface for an uninterruptible power supply (UPS) that powers its outlets from a battery when the mains fail.
/// </summary>
[SubjectAbstraction]
[Description("Uninterruptible power supply (UPS) that powers its outlets from a battery when the mains fail.")]
public interface IUninterruptiblePowerSupply : IBatteryState
{
    /// <summary>
    /// Whether the outlets run from the battery, because the mains failed or during a self test.
    /// </summary>
    [State(IsDiscrete = true, Position = 345)]
    bool? IsRunningOnBattery { get; }

    /// <summary>
    /// The remaining battery runtime at the current load.
    /// </summary>
    [State(Position = 346)]
    TimeSpan? RemainingBatteryRuntime { get; }

    /// <summary>
    /// Whether the UPS asks for its battery to be replaced.
    /// </summary>
    [State(IsDiscrete = true, Position = 347)]
    bool? IsBatteryReplacementNeeded { get; }
}
