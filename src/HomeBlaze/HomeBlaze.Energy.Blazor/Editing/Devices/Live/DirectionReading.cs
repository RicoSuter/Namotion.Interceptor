using HomeBlaze.Energy.Blazor.Texts;

namespace HomeBlaze.Energy.Blazor.Editing.Devices.Live;

/// <summary>What the direction of a power means right now, so that an owner sees a wrong one before it is saved.</summary>
/// <param name="Direction">What the energy manager would understand, such as "importing".</param>
/// <param name="Power">How much, such as "1.2 kW", or null while nothing flows.</param>
/// <param name="Detail">How to check it.</param>
/// <param name="State">What the text says about the direction.</param>
internal sealed record DirectionReading(string Direction, string? Power, string Detail, DirectionState State)
{
    /// <summary>The power in W up to which nothing flows, because meters show a few watts also then.</summary>
    public const decimal IdlePower = 20m;

    /// <summary>The text for a power of this moment, such as "Now importing 1.2 kW".</summary>
    public string Now => Power is null ? $"Now {Direction}" : $"Now {Direction} {Power}";

    /// <summary>The text for an older power, such as "25 min ago: importing 1.2 kW".</summary>
    public string GetPast(TimeSpan age) => $"{EnergyFormat.Duration(age)} ago: {Direction}{(Power is null ? null : $" {Power}")}";

    /// <param name="kind">What the power belongs to.</param>
    /// <param name="value">The value in W as the device reports it.</param>
    /// <param name="isInverted">Whether it counts the other way round.</param>
    /// <exception cref="ArgumentOutOfRangeException">The value has no direction.</exception>
    public static DirectionReading Create(DeviceValueKind kind, decimal value, bool isInverted)
    {
        var power = isInverted ? -value : value;
        return kind switch
        {
            DeviceValueKind.GridPower => CreateGrid(power),
            DeviceValueKind.SolarPower => CreateSolar(power),
            DeviceValueKind.BatteryPower => CreateBattery(power),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The value has no direction.")
        };
    }

    private static DirectionReading CreateGrid(decimal power) => power switch
    {
        > IdlePower => new("importing", Format(power), "You buy from the grid at this moment.", DirectionState.Clear),
        < -IdlePower => new("exporting", Format(power), "You sell to the grid at this moment.", DirectionState.Clear),
        _ => new("neither importing nor exporting", null, "Look again when a large device runs. Then you buy from the grid.", DirectionState.Idle)
    };

    private static DirectionReading CreateSolar(decimal power) => power switch
    {
        > IdlePower => new("producing", Format(power), "The panels deliver at this moment.", DirectionState.Clear),
        < -IdlePower => new(
            "consuming", Format(power), "Solar panels cannot do that, so the direction is probably wrong.", DirectionState.Doubtful),
        _ => new("producing nothing", null, "Look again when the sun shines.", DirectionState.Idle)
    };

    private static DirectionReading CreateBattery(decimal power) => power switch
    {
        > IdlePower => new("discharging", Format(power), "The battery supplies the house now.", DirectionState.Clear),
        < -IdlePower => new("charging", Format(power), "The battery gets filled at this moment.", DirectionState.Clear),
        _ => new("neither charging nor discharging", null, "Look again in the evening. Then the battery supplies the house.", DirectionState.Idle)
    };

    private static string Format(decimal power) => EnergyFormat.Power(Math.Abs(power));
}
