using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// State of one end of a charging cable: a charger or a device that is charged, such as a vehicle.
/// </summary>
[SubjectAbstraction]
[Description("Reports whether a charging cable is plugged in, whether it charges or waits for power, and with which power.")]
public interface IChargingState
{
    /// <summary>
    /// Whether the charging cable is plugged in.
    /// </summary>
    [State(IsDiscrete = true, Position = 101)]
    [Category("Charging")]
    bool? IsPluggedIn { get; }

    /// <summary>
    /// Whether charging is currently active.
    /// </summary>
    [State(IsDiscrete = true, Position = 102)]
    [Category("Charging")]
    bool? IsCharging { get; }

    /// <summary>
    /// Whether power is missing that this end waits for, or null when unknown. A charger reports true when the installation leaves no power for it, for
    /// example because of power sharing or load management, and false while it withholds power itself, for example while charging is paused, it is locked,
    /// or it follows a schedule or its own solar mode, which <see cref="IVehicleChargerState.IsPaused"/> and <see cref="IVehicleChargerState.ControlStatus"/>
    /// report. A vehicle reports true when no power arrives at its plug although it is ready to charge, whatever the cause.
    /// </summary>
    [State(IsDiscrete = true, Position = 106)]
    [Category("Charging")]
    bool? IsWaitingForPower { get; }

    /// <summary>
    /// The current charging power in watts.
    /// </summary>
    [State(Unit = StateUnit.Watt, Position = 330)]
    [Category("Charging")]
    decimal? ChargingPower { get; }

    /// <summary>
    /// The maximum charging power in watts.
    /// </summary>
    [State(Unit = StateUnit.Watt, Position = 331)]
    [Category("Charging")]
    decimal? MaximumChargingPower { get; }
}
