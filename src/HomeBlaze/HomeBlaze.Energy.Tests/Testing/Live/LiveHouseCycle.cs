namespace HomeBlaze.Energy.Tests.Testing.Live;

/// <summary>
/// One decision of a <see cref="LiveHouse"/>: the real powers in W at that moment, the surplus that was calculated, and the setpoints in W, 0 for off.
/// </summary>
internal sealed record LiveHouseCycle(
    TimeSpan Time, decimal Production, decimal GridPower, decimal BatteryPower, decimal Surplus, decimal[] Draws, decimal?[] Powers, decimal[] Setpoints)
{
    public override string ToString()
    {
        var cars = Setpoints.Select((setpoint, index) => $"draws {Draws[index],5:0}, known {Powers[index]?.ToString("0") ?? "-",5}, gets {setpoint,5:0}");
        return $"{Time:hh\\:mm\\:ss}, sun {Production,5:0}, grid {GridPower,6:0}, battery {BatteryPower,6:0}, surplus {Surplus,6:0}: {string.Join(" | ", cars)}";
    }
}
