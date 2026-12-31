using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Light;

/// <summary>
/// State interface for devices with brightness level: the level the light has, or turns on at while it is off.
/// </summary>
[SubjectAbstraction]
[Description("Reports the brightness as a percentage (1=full brightness): the level the light has, or turns on at while it is off. Whether the light is on is IsOn.")]
public interface IBrightnessState
{
    /// <summary>
    /// The brightness level (0..1) the light has, or turns on at while it is off; whether it is on is reported separately.
    /// </summary>
    [State(Unit = StateUnit.Percent, Position = 110)]
    [Category("Light")]
    decimal? Brightness { get; }
}
