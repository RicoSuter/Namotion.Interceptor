using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Devices.Climate;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;
using Namotion.Matter;
using Namotion.Matter.Clusters;
// The property ThermostatMode hides the enum of the same name in the class body.
using Mode = HomeBlaze.Abstractions.Devices.Climate.ThermostatMode;

namespace Namotion.Devices.Matter.Devices;

/// <summary>
/// A Thermostat (0x0301). Its setpoints are those in effect: the unoccupied ones while a thermostat with the Occupancy
/// feature reports that nobody is present, else the occupied ones.
/// </summary>
[InterceptorSubject]
public partial class MatterThermostat : MatterDevice, IThermostat
{
    internal MatterThermostat(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    /// <summary>
    /// Gets LocalTemperature, else the MeasuredValue of a Temperature Measurement cluster on the endpoint, such as for a
    /// thermostat that does not expose its local temperature (LocalTemperatureNotExposed).
    /// </summary>
    [Derived]
    public decimal? Temperature => ThermostatCluster?.LocalTemperature ?? GetCluster<TemperatureMeasurementCluster>(TemperatureMeasurement.Id)?.MeasuredValue;

    [Derived]
    public decimal? HeatingSetpoint
    {
        get
        {
            if (ThermostatCluster is not { } thermostat || !thermostat.HasFeature((uint)Thermostat.Feature.Heating))
            {
                return null;
            }

            return IsUnoccupied(thermostat) ? thermostat.UnoccupiedHeatingSetpoint : thermostat.OccupiedHeatingSetpoint;
        }
    }

    [Derived]
    public decimal? CoolingSetpoint
    {
        get
        {
            if (ThermostatCluster is not { } thermostat || !thermostat.HasFeature((uint)Thermostat.Feature.Cooling))
            {
                return null;
            }

            return IsUnoccupied(thermostat) ? thermostat.UnoccupiedCoolingSetpoint : thermostat.OccupiedCoolingSetpoint;
        }
    }

    [Derived]
    public ThermostatMode? ThermostatMode => ThermostatCluster?.SystemMode is { } systemMode ? MatterConversions.ToThermostatMode(systemMode) : null;

    [Derived]
    public ThermostatRunningState? ThermostatRunningState => ThermostatCluster?.ThermostatRunningState is { } relayState
        ? MatterConversions.ToThermostatRunningState(relayState)
        : null;

    [Derived]
    public override string? IconName => "Thermostat";

    // Enabled while the FeatureMap is unknown, such as while not connected, so that the operation reports why it fails.
    [Derived]
    [PropertyAttribute("SetHeatingSetpoint", KnownAttributes.IsEnabled)]
    public bool SetHeatingSetpoint_IsEnabled => IsEnabled(Thermostat.Feature.Heating);

    [Derived]
    [PropertyAttribute("SetCoolingSetpoint", KnownAttributes.IsEnabled)]
    public bool SetCoolingSetpoint_IsEnabled => IsEnabled(Thermostat.Feature.Cooling);

    private ThermostatCluster? ThermostatCluster => GetCluster<ThermostatCluster>(Thermostat.Id);

    /// <summary>Writes the heating setpoint in effect; the temperature is checked first, also while the device is not connected.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The temperature is outside the range of the wire type.</exception>
    /// <exception cref="ArgumentException">The temperature is not a multiple of 0.01.</exception>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no Thermostat cluster, or it lacks the Heating feature.</exception>
    /// <exception cref="MatterException">The device rejected the setpoint, for example because it is outside its limits.</exception>
    public Task SetHeatingSetpointAsync(decimal temperature, CancellationToken cancellationToken)
    {
        CheckSetpoint(temperature);
        var thermostat = RequireFeature(Thermostat.Feature.Heating, "The thermostat cannot heat.");
        return IsUnoccupied(thermostat)
            ? thermostat.SetUnoccupiedHeatingSetpointAsync(temperature, cancellationToken)
            : thermostat.SetOccupiedHeatingSetpointAsync(temperature, cancellationToken);
    }

    /// <summary>Writes the cooling setpoint in effect; the temperature is checked first, also while the device is not connected.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The temperature is outside the range of the wire type.</exception>
    /// <exception cref="ArgumentException">The temperature is not a multiple of 0.01.</exception>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no Thermostat cluster, or it lacks the Cooling feature.</exception>
    /// <exception cref="MatterException">The device rejected the setpoint, for example because it is outside its limits.</exception>
    public Task SetCoolingSetpointAsync(decimal temperature, CancellationToken cancellationToken)
    {
        CheckSetpoint(temperature);
        var thermostat = RequireFeature(Thermostat.Feature.Cooling, "The thermostat cannot cool.");
        return IsUnoccupied(thermostat)
            ? thermostat.SetUnoccupiedCoolingSetpointAsync(temperature, cancellationToken)
            : thermostat.SetOccupiedCoolingSetpointAsync(temperature, cancellationToken);
    }

    /// <summary>Writes SystemMode: Off; Heat with the Heating feature, Cool with the Cooling feature, or Auto for HeatCool with the AutoMode feature.</summary>
    /// <exception cref="ArgumentException">The mode is Other or not defined.</exception>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no Thermostat cluster, or it lacks the feature of the mode.</exception>
    /// <exception cref="MatterException">The device rejected the mode.</exception>
    public Task SetThermostatModeAsync(ThermostatMode mode, CancellationToken cancellationToken)
    {
        var (systemMode, feature) = mode switch
        {
            Mode.Off => (Thermostat.SystemModeEnum.Off, (Thermostat.Feature?)null),
            Mode.Heat => (Thermostat.SystemModeEnum.Heat, Thermostat.Feature.Heating),
            Mode.Cool => (Thermostat.SystemModeEnum.Cool, Thermostat.Feature.Cooling),
            Mode.HeatCool => (Thermostat.SystemModeEnum.Auto, Thermostat.Feature.AutoMode),
            _ => throw new ArgumentException($"The mode {mode} cannot be set.", nameof(mode))
        };

        var thermostat = feature is { } required
            ? RequireFeature(required, $"The thermostat has no {mode} mode.")
            : RequireCluster<ThermostatCluster>(Thermostat.Id);
        return thermostat.SetSystemModeAsync(systemMode, cancellationToken);
    }

    /// <summary>Checks the temperature as the setpoint setters do, so that its errors name it and do not depend on the connection.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The temperature is outside the range of the wire type.</exception>
    /// <exception cref="ArgumentException">The temperature is not a multiple of 0.01.</exception>
    private static void CheckSetpoint(decimal temperature)
        // 100m and the short range mirror the "temperature" semantic unit of the generator's states.json.
        => MatterUnits.ToWire(temperature, 100m, short.MinValue, short.MaxValue, nameof(temperature));

    /// <exception cref="InvalidOperationException">The device is not connected.</exception>
    /// <exception cref="NotSupportedException">The endpoint has no Thermostat cluster, or it lacks the feature.</exception>
    private ThermostatCluster RequireFeature(Thermostat.Feature feature, string message)
    {
        var thermostat = RequireCluster<ThermostatCluster>(Thermostat.Id);
        return thermostat.HasFeature((uint)feature) ? thermostat : throw new NotSupportedException(message);
    }

    private bool IsEnabled(Thermostat.Feature feature)
        => ThermostatCluster is { } thermostat && (thermostat.FeatureMap is null || thermostat.HasFeature((uint)feature));

    /// <summary>Gets whether a thermostat with the Occupancy feature reports that nobody is present.</summary>
    private static bool IsUnoccupied(ThermostatCluster thermostat)
        => thermostat.HasFeature((uint)Thermostat.Feature.Occupancy) &&
           thermostat.Occupancy is { } occupancy && (occupancy & Thermostat.OccupancyBitmap.Occupied) == 0;
}
