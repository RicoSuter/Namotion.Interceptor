using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Charging current limits of an electric vehicle charger.
/// </summary>
[SubjectAbstraction]
[Description("Reports on how many phases a vehicle charges and the current limits of the charger.")]
public interface IVehicleChargerCurrentState
{
    /// <summary>
    /// The lowest current a charger can offer a vehicle, in amperes (IEC 61851).
    /// </summary>
    public const int LowestChargingCurrent = 6;

    /// <summary>
    /// The number of phases the vehicle charges on, or null when unknown.
    /// </summary>
    [State(Position = 332)]
    [Category("Charging")]
    int? ChargingPhases { get; }

    /// <summary>
    /// The configured maximum charging current per phase in amperes.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 333)]
    [Category("Charging")]
    decimal? MaximumChargingCurrent { get; }

    /// <summary>
    /// The most current the installation allows per phase in amperes.
    /// </summary>
    [State(Unit = StateUnit.Ampere, Position = 334)]
    [Category("Charging")]
    decimal? MaximumAvailableChargingCurrent { get; }
}
