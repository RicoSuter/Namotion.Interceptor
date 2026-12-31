namespace HomeBlaze.Abstractions.Attributes;

/// <summary>
/// Units for state property values.
/// </summary>
/// <remarks>Add a new unit at the end: a compiled plugin holds the number of a unit, not its name.</remarks>
public enum StateUnit
{
    Default,

    /// <summary>
    /// A fraction from 0 to 1, displayed and entered in the operation dialog as 0 to 100 %.
    /// </summary>
    Percent,

    DegreeCelsius,
    Watt,
    Kilowatt,
    WattHour,
    Volt,
    Ampere,
    Hertz,
    Lumen,
    Lux,
    Meter,
    Kilometer,
    Millimeter,
    MillimeterPerHour,
    Kilobyte,
    KilobytePerSecond,
    MegabitPerSecond,
    LiterPerHour,
    KilowattHour,
    Milliampere,
    Currency,
    HexColor,
    MeterPerSecond,
    Hectopascal,
    Degree,
    UvIndex,
    Byte,
    Kelvin,
    Minute,
    Hour,
    VoltAmpere,
    VoltAmpereReactive,
    VoltAmpereHour,
    VoltAmpereReactiveHour,
    AmpereHour,
    WattPerSquareMeter,

    /// <summary>
    /// A power level in decibels relative to one milliwatt, such as the received signal strength of a radio.
    /// </summary>
    DecibelMilliwatt,

    /// <summary>
    /// A speed in kilometers per hour, such as the speed of a vehicle.
    /// </summary>
    KilometerPerHour,

    /// <summary>
    /// A pressure in bar, such as the pressure of a tire.
    /// </summary>
    Bar,

    /// <summary>
    /// A concentration in parts per million, such as the carbon dioxide in the air.
    /// </summary>
    PartsPerMillion,

    /// <summary>
    /// A mass concentration in micrograms per cubic meter, such as the particulate matter in the air.
    /// </summary>
    MicrogramPerCubicMeter,

    /// <summary>
    /// A frequency or bandwidth in megahertz, such as the channel width of a Wi-Fi radio.
    /// </summary>
    Megahertz
}
