using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Combined interface for electric vehicle chargers.
/// </summary>
[SubjectAbstraction]
[Description("Electric vehicle charger with state and control.")]
public interface IVehicleCharger : IVehicleChargerState, IVehicleChargerController, ILastUpdatedProvider
{
}
