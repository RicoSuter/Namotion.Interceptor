using HomeBlaze.Energy.Blazor.Texts;
using HomeBlaze.Energy.Loads;
using HomeBlaze.Energy.Results;

namespace HomeBlaze.Energy.Blazor.Decisions.Cars;

/// <summary>Says which car is plugged in at a wallbox and how full it is, for a wallbox whose cars are set up.</summary>
internal static class CarText
{
    /// <summary>Describes the car in one line, such as "Small car, about 46%, read 2 h ago", or returns null for a wallbox without cars.</summary>
    public static string? Describe(FlexibleLoadAdapter load, DateTimeOffset now) => load switch
    {
        not ChargerLoad { Vehicles.Count: > 0 } => null,
        ChargerLoad { VehicleSelection: { Name: null } } => "A guest",
        ChargerLoad { VehicleStatus: { } status } => $"{status.Name}, {CarLevelText.Describe(status, now)}",
        ChargerLoad { AssumedVehicle: { } name } => name,
        _ => "It is not known which car it is"
    };

    /// <summary>
    /// Says what is different for the car in the simulation, or returns null when that is nothing or not known. The simulation only knows what the cars have
    /// reported, so it can follow another one than the owner has picked.
    /// </summary>
    /// <param name="load">The wallbox.</param>
    /// <param name="session">The charge of the car that is plugged in, or null without one.</param>
    public static string? DescribeSimulation(FlexibleLoadAdapter load, SessionResult? session)
    {
        if (load is not ChargerLoad { Vehicles.Count: > 0 } charger || session?.Vehicle is not { } simulated)
        {
            return null;
        }

        var isPicked = charger.VehicleSelection is not null;
        return simulated.Name switch
        {
            null => charger.AssumedVehicle is null ? null : "The simulation cannot tell which car it is.",
            { } name when isPicked && name != charger.AssumedVehicle => $"The simulation takes it for \"{name}\".",
            _ => DescribeLevel(session)
        };
    }

    private static string? DescribeLevel(SessionResult session) =>
        session is { WithManager.Level: { } level, Real.Level: { } realLevel } && EnergyFormat.Percent(level) != EnergyFormat.Percent(realLevel)
            ? $"It would have about {EnergyFormat.Percent(level)} now."
            : null;
}
