namespace Namotion.Devices.Matter.Generator.States;

/// <summary>How a generated attribute property is state: the <c>[State]</c> it carries.</summary>
/// <param name="IsDiscrete">Whether the value is a bool, an enum or a bitmap.</param>
/// <param name="IsCumulative">Whether the value is a counter that only grows.</param>
/// <param name="IsHistorized">Whether history records the value, when it can record its type.</param>
public sealed record StateInfo(bool IsDiscrete, bool IsCumulative, bool IsHistorized);
