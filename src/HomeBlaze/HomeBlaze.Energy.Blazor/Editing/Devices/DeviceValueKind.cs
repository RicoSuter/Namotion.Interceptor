namespace HomeBlaze.Energy.Blazor.Editing.Devices;

/// <summary>What an address of the configuration of an energy manager must lead to.</summary>
public enum DeviceValueKind
{
    /// <summary>The power at the connection to the grid.</summary>
    GridPower,

    /// <summary>The power of a solar system.</summary>
    SolarPower,

    /// <summary>The power of a house battery.</summary>
    BatteryPower,

    /// <summary>The charge level of a house battery.</summary>
    BatteryLevel,

    /// <summary>A wallbox, whose values are found by its type.</summary>
    Charger,

    /// <summary>A car that reports its charge level, whose values are found by its type.</summary>
    Car
}
