namespace HomeBlaze.Energy.Simulation.Recording.Sources;

/// <summary>
/// The recorded values of a car that can be plugged in at a charger. The same car can belong to several chargers.
/// </summary>
/// <param name="LoadId">The <see cref="RecordedCharger.Id"/> of the charger.</param>
/// <param name="Name">The name of the car, unique for the charger.</param>
/// <param name="LevelPath">Path of the recorded charge level from 0 to 1 in the history.</param>
/// <param name="ChargeLimitPath">Path of the recorded level at which the car stops charging in the history.</param>
/// <param name="IsPluggedInPath">Path of the recorded plug state of the car in the history.</param>
/// <param name="IsChargingPath">Path in the history that says whether the car charges.</param>
internal sealed record RecordedVehicle(
    string LoadId, string Name, string LevelPath, string ChargeLimitPath, string IsPluggedInPath, string IsChargingPath);
