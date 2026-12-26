using HomeBlaze.Abstractions.Attributes;
using Namotion.Devices.ZWave.Mapping;
using Namotion.ZWave.CommandClasses;

namespace Namotion.Devices.ZWave;

public partial class ZWaveDevice
{
    /// <summary>Gets the battery, or null for a node without Battery.</summary>
    [State]
    public partial ZWaveBattery? Battery { get; internal set; }

    /// <summary>Gets the tamper sensor, or null for a node that reports no tampering.</summary>
    [State]
    public partial ZWaveTamperSensor? Tamper { get; internal set; }

    /// <summary>Gets the switches by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveSwitch> Switches { get; internal set; }

    /// <summary>Gets the dimmers by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveDimmer> Dimmers { get; internal set; }

    /// <summary>Gets the roller shutters by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveRollerShutter> RollerShutters { get; internal set; }

    /// <summary>Gets the electric meters by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveMeter> Meters { get; internal set; }

    /// <summary>Gets the temperature sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveTemperatureSensor> TemperatureSensors { get; internal set; }

    /// <summary>Gets the humidity sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveHumiditySensor> HumiditySensors { get; internal set; }

    /// <summary>Gets the light sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveLightSensor> LightSensors { get; internal set; }

    /// <summary>Gets the rain sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveRainSensor> RainSensors { get; internal set; }

    /// <summary>Gets the carbon dioxide sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveCarbonDioxideSensor> CarbonDioxideSensors { get; internal set; }

    /// <summary>Gets the door sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveDoorSensor> DoorSensors { get; internal set; }

    /// <summary>Gets the presence sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWavePresenceSensor> PresenceSensors { get; internal set; }

    /// <summary>Gets the water leak sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveWaterLeakSensor> WaterLeakSensors { get; internal set; }

    /// <summary>Gets the smoke sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveSmokeSensor> SmokeSensors { get; internal set; }

    /// <summary>Gets the carbon monoxide sensors by endpoint index.</summary>
    [State]
    public partial Dictionary<int, ZWaveCarbonMonoxideSensor> CarbonMonoxideSensors { get; internal set; }

    /// <summary>Gets the Central Scene buttons by scene number.</summary>
    [State]
    public partial Dictionary<int, ZWaveButton> Buttons { get; internal set; }

    /// <summary>Gets the last notification per type, by <c>"{endpoint}-{type}"</c>.</summary>
    [State]
    public partial Dictionary<string, ZWaveNotification> Notifications { get; internal set; }

    /// <summary>
    /// Gets the readings without a contract, by <c>"{endpoint}-{name}"</c>, such as <c>"0-Voltage"</c> or
    /// <c>"0-ThermostatSetpoint-Heating1-Value-Scale0"</c>.
    /// </summary>
    [State]
    public partial Dictionary<string, ZWaveValue> Values { get; internal set; }

    /// <summary>
    /// Creates the planned components that are missing and removes the ones the facts no longer contain, unless they come
    /// from reports of a report-defined command class or are values of reports without a typed mapping. Runs only when the
    /// node's interview is complete.
    /// </summary>
    internal void ReconcileComponents()
    {
        var plan = ZWaveComponentPlanner.Plan(_facts);
        _plan = plan;
        HasCompletedInterview = true;
        foreach (var component in ZWaveComponentSlots.Reconcile(this, plan))
        {
            component.Dispose();
        }
    }

    // Returns the component of the key, or creates it when its command class is report-defined there and the node is
    // complete.
    private ZWaveComponent? GetOrCreate(ZWaveComponentKey key, ZWaveCommandClassId source) =>
        ZWaveComponentSlots.GetOrCreate(this, key, source);

    // As GetOrCreate, but an ambiguous effect creates nothing.
    private ZWaveComponent? GetOrCreateFor(ZWaveNotificationEffect effect, ZWaveComponentKey key, ZWaveCommandClassId source) =>
        effect.IsAmbiguous ? ZWaveComponentSlots.Get(this, key) : ZWaveComponentSlots.GetOrCreate(this, key, source);

    internal bool CanCreate(ZWaveComponentKey key, ZWaveCommandClassId source) => _plan?.IsReportDefined(key, source) == true;

    private List<ZWaveComponent> GetComponents() => ZWaveComponentSlots.GetComponents(this);
}
