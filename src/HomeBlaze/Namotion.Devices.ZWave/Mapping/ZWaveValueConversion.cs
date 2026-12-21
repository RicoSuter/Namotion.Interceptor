namespace Namotion.Devices.ZWave.Mapping;

/// <summary>Converts Z-Wave levels and units into the values of the HomeBlaze contracts and back.</summary>
internal static class ZWaveValueConversion
{
    /// <summary>The highest level of Basic and Multilevel Switch: fully on, or fully open for a motor.</summary>
    public const byte MaximumLevel = 99;

    /// <summary>The Basic and Multilevel Switch value that turns a device on at its last level.</summary>
    public const byte LastLevel = 0xFF;

    /// <summary>Gets the brightness (0 to 1) of a level (0 to 99), rounded to four digits.</summary>
    public static decimal LevelToBrightness(byte level) => Math.Round(level / (decimal)MaximumLevel, 4);

    /// <summary>Gets the level of a brightness: brightness × 99 rounded, at least 1 for a brightness above 0.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The brightness is outside 0 to 1.</exception>
    public static byte BrightnessToLevel(decimal brightness)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(brightness, 0m);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(brightness, 1m);
        var level = (byte)Math.Round(brightness * MaximumLevel, MidpointRounding.AwayFromZero);
        return brightness > 0m && level == 0 ? (byte)1 : level;
    }

    /// <summary>Gets the position (0 open, 1 closed) of a motor level (0 closed, 99 open), rounded to four digits.</summary>
    public static decimal LevelToPosition(byte level) => Math.Round(1m - level / (decimal)MaximumLevel, 4);

    /// <summary>Gets the motor level of a position (0 open, 1 closed).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is outside 0 to 1.</exception>
    public static byte PositionToLevel(decimal position)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(position, 0m);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position, 1m);
        return (byte)Math.Round((1m - position) * MaximumLevel, MidpointRounding.AwayFromZero);
    }

    /// <summary>Converts degrees Fahrenheit to degrees Celsius, rounded to two digits.</summary>
    public static decimal FahrenheitToCelsius(decimal fahrenheit) => Math.Round((fahrenheit - 32m) * 5m / 9m, 2);

    /// <summary>Converts a percentage (0 to 100) to a fraction (0 to 1).</summary>
    public static decimal PercentToFraction(decimal percent) => percent / 100m;

    /// <summary>Converts kilowatt-hours to watt-hours.</summary>
    public static decimal KilowattHoursToWattHours(decimal kilowattHours) => kilowattHours * 1000m;

    /// <summary>Converts inches to millimeters, also per hour.</summary>
    public static decimal InchesToMillimeters(decimal inches) => inches * 25.4m;
}
