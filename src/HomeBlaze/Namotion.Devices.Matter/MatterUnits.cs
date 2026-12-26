using System.Globalization;

namespace Namotion.Devices.Matter;

/// <summary>Converts the values of the generated cluster subjects between their wire units and their HomeBlaze units.</summary>
internal static class MatterUnits
{
    /// <summary>
    /// Converts a value in a HomeBlaze unit to its wire value: the value times <paramref name="divisor"/>, the number of
    /// wire steps per unit, an integer whose inverse decimal holds exactly, such as 100 or 200.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The wire value is outside <paramref name="minimum"/> to <paramref name="maximum"/>.</exception>
    /// <exception cref="ArgumentException">The value is not a whole number of wire steps.</exception>
    public static long ToWire(decimal value, decimal divisor, long minimum, long maximum, string parameterName)
    {
        // Checked in the HomeBlaze unit, so that the product cannot overflow.
        if (value < minimum / divisor || value > maximum / divisor)
        {
            throw new ArgumentOutOfRangeException(
                parameterName, value, string.Create(CultureInfo.InvariantCulture, $"The value must be from {minimum / divisor} to {maximum / divisor}."));
        }

        var wire = value * divisor;
        return wire == decimal.Truncate(wire)
            ? (long)wire
            : throw new ArgumentException(string.Create(CultureInfo.InvariantCulture, $"The value must be a multiple of {1 / divisor}."), parameterName);
    }

    /// <summary>Converts a value in a HomeBlaze unit to its wire value; null gives null.</summary>
    /// <inheritdoc cref="ToWire(decimal, decimal, long, long, string)" path="/exception" />
    public static long? ToWire(decimal? value, decimal divisor, long minimum, long maximum, string parameterName)
        => value is { } item ? ToWire(item, divisor, minimum, maximum, parameterName) : null;

    /// <summary>Converts an illuminance in 10,000 × log10(lux) + 1 to lux, rounded to 0.01 lux; 0, too low to measure, gives 0.</summary>
    public static decimal FromLogLux(ushort value)
        // Hundredths divided by 100m keep the decimal normalized: 2, not 2.00.
        => value == 0 ? 0m : (long)Math.Round(Math.Pow(10, (value - 1) / 10000.0) * 100) / 100m;
}
