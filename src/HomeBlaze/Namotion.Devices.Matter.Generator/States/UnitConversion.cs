using System.Globalization;
using HomeBlaze.Abstractions.Attributes;

namespace Namotion.Devices.Matter.Generator.States;

/// <summary>How a generated property or parameter converts between its wire value and its HomeBlaze unit.</summary>
/// <param name="Unit">The HomeBlaze unit.</param>
/// <param name="Factor">The HomeBlaze value of one wire step: 1, an integer, or 1 divided by an integer; 1 when <paramref name="IsLogLux"/>.</param>
/// <param name="IsLogLux">Whether the wire value is an illuminance in 10,000 × log10(lux) + 1, which converts to lux and is never written.</param>
public sealed record UnitConversion(StateUnit Unit, decimal Factor, bool IsLogLux)
{
    /// <summary>Gets whether the value is a <see cref="decimal"/> in the HomeBlaze unit; with a factor of 1 it keeps its integer type.</summary>
    public bool IsDecimal => IsLogLux || Factor != 1;

    /// <summary>Gets the HomeBlaze value of one wire step as text, such as <c>0.01</c>.</summary>
    public string Step => Format(Factor);

    /// <summary>Gets the number of wire steps in one HomeBlaze unit as a C# literal, such as <c>100m</c>: the multiplier of a write.</summary>
    public string Divisor => Format(1 / Factor) + "m";

    /// <summary>
    /// Gets the expression that converts the wire value <paramref name="wire"/> to the HomeBlaze unit. A factor of 1
    /// divided by an integer divides, which keeps the decimal normalized (21.5, not the 21.50 of a multiplication).
    /// </summary>
    public string GetReadExpression(string wire)
    {
        if (IsLogLux)
        {
            return $"MatterUnits.FromLogLux({wire})";
        }

        if (Factor == 1)
        {
            return wire;
        }

        return Factor > 1 ? $"{wire} * {Format(Factor)}m" : $"{wire} / {Divisor}";
    }

    /// <summary>Gets the code that converts a wire value, such as <c>wire / 100</c>, or null for a factor of 1, which converts nothing.</summary>
    public string? Code
    {
        get
        {
            if (IsLogLux)
            {
                return "FromLogLux(wire)";
            }

            if (Factor == 1)
            {
                return null;
            }

            return Factor > 1 ? $"wire * {Format(Factor)}" : $"wire / {Format(1 / Factor)}";
        }
    }

    /// <summary>Gets the unit and the code that converts a wire value, such as <c>DegreeCelsius, wire / 100</c>.</summary>
    public override string ToString() => Code is null ? Unit.ToString() : $"{Unit}, {Code}";

    private static string Format(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
}
