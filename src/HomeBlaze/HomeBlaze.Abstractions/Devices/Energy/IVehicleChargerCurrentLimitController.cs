using System.ComponentModel;

using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Sets the limit of the charging current of an electric vehicle charger, see <see cref="IVehicleChargerCurrentLimitState"/>.
/// </summary>
/// <remarks>
/// A command can complete before the state shows its effect.
/// </remarks>
[SubjectAbstraction]
[Description("Sets the limit of the charging current of a vehicle charger.")]
public interface IVehicleChargerCurrentLimitController
{
    /// <summary>
    /// Sets <see cref="IVehicleChargerCurrentLimitState.ChargingCurrentLimit"/>. It does not resume a paused charger: the limit applies once charging resumes.
    /// </summary>
    /// <param name="amperes">The current per phase in amperes, from the lowest to the highest one that the charger supports.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">The charger does not support this current, for example because it takes only whole amperes.</exception>
    /// <exception cref="InvalidOperationException">The command was not sent or not confirmed. An unconfirmed command may still take effect.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled. The command may still take effect.</exception>
    [Operation(Title = "Set Charging Current Limit")]
    [Category("Charging")]
    Task SetChargingCurrentLimitAsync([OperationParameter(Unit = StateUnit.Ampere)] decimal amperes, CancellationToken cancellationToken);
}
