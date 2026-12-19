namespace HomeBlaze.Abstractions.Devices.Energy;

/// <summary>
/// Controller interface for the charging current of electric vehicle chargers.
/// </summary>
public interface IVehicleChargerCurrentController
{
    /// <summary>
    /// Sets the maximum charging current per phase.
    /// </summary>
    /// <param name="amperes">The current in amperes, from <see cref="IVehicleChargerCurrentState.LowestChargingCurrent"/> up to the most the charger supports.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ArgumentOutOfRangeException">The charger does not support this current.</exception>
    /// <exception cref="InvalidOperationException">The command was not sent or not confirmed. An unconfirmed command may still take effect.</exception>
    Task SetMaximumChargingCurrentAsync(int amperes, CancellationToken cancellationToken);
}
