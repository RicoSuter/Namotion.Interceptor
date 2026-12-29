namespace Namotion.ZWave.CommandClasses;

public sealed partial record BatteryReport
{
    private const byte LowBatteryWarning = 0xFF;
    private const byte FullLevel = 100;

    /// <summary>Gets the level in percent, or null when the report is the low battery warning or out of range.</summary>
    public byte? Level => BatteryLevel <= FullLevel ? BatteryLevel : null;

    /// <summary>Gets whether the report is the low battery warning (level 0xFF).</summary>
    public bool IsLow => BatteryLevel == LowBatteryWarning;
}
