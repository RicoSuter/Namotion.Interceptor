namespace Namotion.Devices.Matter.Generator.States;

/// <summary>How a generated attribute property is state: the <c>[State]</c> it carries.</summary>
/// <param name="Unit">The unit of the value and its conversion from the wire value.</param>
public sealed record StateInfo(UnitConversion Unit);
