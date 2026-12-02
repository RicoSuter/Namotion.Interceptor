namespace Namotion.Devices.ZWave.Mapping;

/// <summary>The kinds of component a device has, one per component class.</summary>
internal enum ZWaveComponentKind
{
    Switch,
    Dimmer,
    RollerShutter,
    Meter,
    TemperatureSensor,
    HumiditySensor,
    LightSensor,
    RainSensor,
    CarbonDioxideSensor,
    DoorSensor,
    PresenceSensor,
    WaterLeakSensor,
    SmokeSensor,
    CarbonMonoxideSensor,
    Button,
    Notification,
    Sensor,
    Battery,
    Tamper
}
