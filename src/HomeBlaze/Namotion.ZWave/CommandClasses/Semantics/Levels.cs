namespace Namotion.ZWave.CommandClasses;

public sealed partial record BasicReport
{
    /// <summary>Gets the current level (0 to 99), or null when it is unknown.</summary>
    public byte? CurrentLevel => ZWaveLevel.ToLevel(CurrentValue);
}

public sealed partial record SwitchMultilevelReport
{
    /// <summary>Gets the current level (0 to 99), or null when it is unknown.</summary>
    public byte? CurrentLevel => ZWaveLevel.ToLevel(CurrentValue);
}

public sealed partial record SwitchBinaryReport
{
    /// <summary>Gets whether the switch is on, or null when its state is unknown.</summary>
    public bool? IsOn => ZWaveLevel.ToOnOff((byte)CurrentValue);
}

public sealed partial record SensorBinaryReport
{
    /// <summary>Gets whether the sensor detected an event (0xFF) or is idle (0x00), or null for another value.</summary>
    public bool? IsDetected => SensorValue switch
    {
        SensorBinarySensorValue.Idle => false,
        SensorBinarySensorValue.DetectedAnEvent => true,
        _ => null
    };
}

public sealed partial record SensorAlarmReport
{
    /// <summary>Gets whether the sensor reports an alarm (any state but 0).</summary>
    public bool IsAlarm => SensorState != 0;
}
