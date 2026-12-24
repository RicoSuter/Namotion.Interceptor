namespace HomeBlaze.Samples.Charging;

/// <summary>
/// What a charger uses of its house, under the name that it has there.
/// </summary>
/// <param name="house">The house.</param>
/// <param name="name">The name of the charger in the house.</param>
internal sealed class ChargerConnection(SimulatedHouse house, string name)
{
    /// <summary>
    /// Changes the charger at once.
    /// </summary>
    /// <exception cref="InvalidOperationException">The house is not running.</exception>
    public void Change(ChargerChange change) => house.ChangeCharger(name, change);
}
