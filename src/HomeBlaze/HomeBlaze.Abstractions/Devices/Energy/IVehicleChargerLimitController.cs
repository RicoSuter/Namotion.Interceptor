namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Controller interface for the limit of the charging current of electric vehicle chargers.
/// </summary>
public interface IVehicleChargerLimitController
{
    /// <summary>
    /// Sets the most current per phase that a vehicle can draw, see <see cref="IVehicleChargerLimitState.ChargingCurrentLimit"/>.
    /// </summary>
    /// <param name="amperes">The current in amperes, from the lowest to the highest one that the charger supports.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">The charger does not support this current.</exception>
    /// <exception cref="InvalidOperationException">The command was not sent or not confirmed. An unconfirmed command may still take effect.</exception>
    Task SetChargingCurrentLimitAsync(int amperes, CancellationToken cancellationToken);
}
