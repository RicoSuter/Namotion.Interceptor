using System.Reflection;
using Namotion.Devices.Matter.Capabilities;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Tests.Capabilities;

public class MatterMeterKindTests
{
    // The device types that consume power themselves, such as appliances, lights, sensors and controllers. The code needs
    // only the other set; this one makes every device type of a new data model a deliberate choice.
    private static readonly uint[] ConsumingDeviceTypes =
    [
        DeviceTypes.DoorLock, DeviceTypes.DoorLockController, DeviceTypes.GenericSwitch, DeviceTypes.OtaProvider,
        DeviceTypes.ContactSensor, DeviceTypes.Speaker, DeviceTypes.CastingVideoPlayer, DeviceTypes.ContentApp,
        DeviceTypes.ModeSelect, DeviceTypes.BasicVideoPlayer, DeviceTypes.CastingVideoClient, DeviceTypes.VideoRemoteControl,
        DeviceTypes.Fan, DeviceTypes.AirQualitySensor, DeviceTypes.AirPurifier, DeviceTypes.IrrigationSystem,
        DeviceTypes.WaterFreezeDetector, DeviceTypes.WaterValve, DeviceTypes.WaterLeakDetector, DeviceTypes.RainSensor,
        DeviceTypes.SoilSensor, DeviceTypes.Refrigerator, DeviceTypes.TemperatureControlledCabinet, DeviceTypes.RoomAirConditioner,
        DeviceTypes.LaundryWasher, DeviceTypes.RoboticVacuumCleaner, DeviceTypes.Dishwasher, DeviceTypes.SmokeCoAlarm,
        DeviceTypes.CookSurface, DeviceTypes.Cooktop, DeviceTypes.MicrowaveOven, DeviceTypes.ExtractorHood, DeviceTypes.Oven,
        DeviceTypes.LaundryDryer, DeviceTypes.NetworkInfrastructureManager, DeviceTypes.ThreadBorderRouter, DeviceTypes.OnOffLight,
        DeviceTypes.DimmableLight, DeviceTypes.OnOffLightSwitch, DeviceTypes.DimmerSwitch, DeviceTypes.ColorDimmerSwitch,
        DeviceTypes.LightSensor, DeviceTypes.OccupancySensor, DeviceTypes.ColorTemperatureLight, DeviceTypes.ExtendedColorLight,
        DeviceTypes.JointFabricAdministrator, DeviceTypes.Intercom, DeviceTypes.AudioDoorbell, DeviceTypes.Camera,
        DeviceTypes.VideoDoorbell, DeviceTypes.FloodlightCamera, DeviceTypes.SnapshotCamera, DeviceTypes.Chime,
        DeviceTypes.CameraController, DeviceTypes.Doorbell, DeviceTypes.WindowCovering, DeviceTypes.WindowCoveringController,
        DeviceTypes.Closure, DeviceTypes.ClosurePanel, DeviceTypes.ClosureController, DeviceTypes.Thermostat,
        DeviceTypes.TemperatureSensor, DeviceTypes.Pump, DeviceTypes.PumpController, DeviceTypes.PressureSensor,
        DeviceTypes.FlowSensor, DeviceTypes.HumiditySensor, DeviceTypes.HeatPump, DeviceTypes.ThermostatController,
        DeviceTypes.EnergyEvse, DeviceTypes.WaterHeater, DeviceTypes.ControlBridge, DeviceTypes.OnOffSensor
    ];

    [Fact]
    public void WhenEveryDeviceTypeIsClassified_ThenEachIsEitherConsumingOrNot()
    {
        // Arrange
        var deviceTypes = typeof(DeviceTypes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => (field.Name, Id: (uint)field.GetRawConstantValue()!))
            .ToArray();

        // Act
        var misclassified = deviceTypes
            .Where(type => ConsumingDeviceTypes.Contains(type.Id) == MatterMeterKind.NonConsumingDeviceTypes.Contains(type.Id))
            .Select(type => type.Name)
            .ToArray();

        // Assert
        Assert.NotEmpty(deviceTypes);
        Assert.True(misclassified.Length == 0, $"Consuming and in {nameof(MatterMeterKind.NonConsumingDeviceTypes)}, or neither: {string.Join(", ", misclassified)}.");
        Assert.Equal(deviceTypes.Length, ConsumingDeviceTypes.Distinct().Count() + MatterMeterKind.NonConsumingDeviceTypes.Count);
    }
}
