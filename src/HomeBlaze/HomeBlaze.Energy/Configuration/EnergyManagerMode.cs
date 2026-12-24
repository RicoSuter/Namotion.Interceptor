namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// Whether an energy manager only simulates or also controls the loads.
/// </summary>
public enum EnergyManagerMode
{
    /// <summary>The manager only simulates. It sends no command, except to give back devices that it has controlled before.</summary>
    Simulation,

    /// <summary>The manager controls the loads while <see cref="EnergyManager.IsEnabled"/> is set. The simulation goes on next to it.</summary>
    Active
}
