using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Inputs;

/// <summary>
/// Interface for buttons that report how often they were pressed in a quick sequence, such as a double press.
/// A plain <see cref="IButtonDevice"/> never reports a count.
/// </summary>
[SubjectAbstraction]
[Description("Reports button presses with the number of presses in a quick sequence.")]
public interface IMultiPressButtonDevice : IButtonDevice
{
    /// <summary>
    /// The number of presses of the gesture that a <see cref="Inputs.ButtonState.Release"/> or
    /// <see cref="Inputs.ButtonState.LongRelease"/> ends, set together with that state and null in every other state. A
    /// hold (<see cref="Inputs.ButtonState.Down"/>, possibly <see cref="Inputs.ButtonState.Repeat"/>, then
    /// <see cref="Inputs.ButtonState.LongRelease"/>) is one press, so its <see cref="Inputs.ButtonState.LongRelease"/>
    /// reports 1; a long double press reports 2.
    /// </summary>
    /// <remarks>
    /// When the protocol signals the end of a gesture (such as Matter MultiPressComplete, Z-Wave Central Scene or
    /// zigbee2mqtt actions), only the final count is reported, with the <see cref="Inputs.ButtonState.Release"/> or
    /// <see cref="Inputs.ButtonState.LongRelease"/> that ends it. Only a device whose protocol reports each press before it
    /// knows that the sequence ended (such as Hue) may report the earlier presses as their own
    /// <see cref="Inputs.ButtonState.Release"/> with a lower count, so a consumer that tells a single from a double press
    /// reacts to the highest count.
    /// </remarks>
    [State(IsDiscrete = true, Position = 151)]
    int? PressCount { get; }
}
