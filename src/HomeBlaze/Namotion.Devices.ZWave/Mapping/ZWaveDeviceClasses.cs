namespace Namotion.Devices.ZWave.Mapping;

/// <summary>The device classes (SDS14224) that decide how Basic and Multilevel Switch are shown.</summary>
internal static class ZWaveDeviceClasses
{
    /// <summary>Generic device class Binary Switch: Basic becomes a switch.</summary>
    public const byte GenericBinarySwitch = 0x10;

    /// <summary>Generic device class Multilevel Switch: Basic becomes a dimmer.</summary>
    public const byte GenericMultilevelSwitch = 0x11;

    /// <summary>Generic device class Window Covering.</summary>
    public const byte GenericWindowCovering = 0x09;

    private const byte SpecificMotorMultiposition = 0x03;
    private const byte SpecificClassAMotorControl = 0x05;
    private const byte SpecificClassBMotorControl = 0x06;
    private const byte SpecificClassCMotorControl = 0x07;

    /// <summary>
    /// Gets whether an endpoint drives a motor, so that its Multilevel Switch is a roller shutter: a window covering, or a
    /// multilevel switch with a motor specific device class.
    /// </summary>
    public static bool IsMotorControl(byte genericDeviceClass, byte specificDeviceClass) =>
        genericDeviceClass == GenericWindowCovering ||
        (genericDeviceClass == GenericMultilevelSwitch &&
         specificDeviceClass is SpecificMotorMultiposition or SpecificClassAMotorControl or SpecificClassBMotorControl or SpecificClassCMotorControl);
}
