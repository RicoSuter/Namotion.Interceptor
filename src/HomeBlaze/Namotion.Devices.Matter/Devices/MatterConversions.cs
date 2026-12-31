using System.Globalization;
using HomeBlaze.Abstractions.Devices.Climate;
using HomeBlaze.Abstractions.Sensors;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices;

/// <summary>Converts Matter attribute values in specification units to HomeBlaze units and back.</summary>
internal static class MatterConversions
{
    /// <summary>The largest level of the Level Control cluster.</summary>
    public const byte MaximumLevel = 254;

    /// <summary>The largest CurrentX and CurrentY of the Color Control cluster.</summary>
    public const ushort MaximumChromaticity = 0xFEFF;

    // The D65 white point, the chromaticity of black, which has none.
    private const double WhitePointX = 0.3127;
    private const double WhitePointY = 0.3290;

    /// <summary>Converts an Occupancy of the Occupancy Sensing cluster to whether presence is detected.</summary>
    public static bool ToIsPresent(OccupancySensing.OccupancyBitmap occupancy) => (occupancy & OccupancySensing.OccupancyBitmap.Occupied) != 0;

    /// <summary>Converts a StateValue of the Boolean State cluster of a contact sensor, true while in contact, to a door state.</summary>
    public static DoorState ToDoorState(bool stateValue) => stateValue ? DoorState.Closed : DoorState.Open;

    /// <summary>
    /// Converts a SystemMode of the Thermostat cluster to a thermostat mode: Auto is HeatCool, EmergencyHeat is Heat,
    /// Precooling is Cool, and FanOnly, Dry, Sleep and any mode the specification adds later are Other.
    /// </summary>
    public static ThermostatMode ToThermostatMode(Thermostat.SystemModeEnum systemMode) => systemMode switch
    {
        Thermostat.SystemModeEnum.Off => ThermostatMode.Off,
        Thermostat.SystemModeEnum.Heat or Thermostat.SystemModeEnum.EmergencyHeat => ThermostatMode.Heat,
        Thermostat.SystemModeEnum.Cool or Thermostat.SystemModeEnum.Precooling => ThermostatMode.Cool,
        Thermostat.SystemModeEnum.Auto => ThermostatMode.HeatCool,
        _ => ThermostatMode.Other
    };

    /// <summary>
    /// Converts a ThermostatRunningState of the Thermostat cluster to a running state: a heat stage gives Heating, else a
    /// cool stage Cooling, else a fan stage Fan, else Idle.
    /// </summary>
    public static ThermostatRunningState ToThermostatRunningState(Thermostat.RelayStateBitmap relayState)
    {
        if ((relayState & (Thermostat.RelayStateBitmap.Heat | Thermostat.RelayStateBitmap.HeatStage2)) != 0)
        {
            return ThermostatRunningState.Heating;
        }

        if ((relayState & (Thermostat.RelayStateBitmap.Cool | Thermostat.RelayStateBitmap.CoolStage2)) != 0)
        {
            return ThermostatRunningState.Cooling;
        }

        return (relayState & (Thermostat.RelayStateBitmap.Fan | Thermostat.RelayStateBitmap.FanStage2 | Thermostat.RelayStateBitmap.FanStage3)) != 0
            ? ThermostatRunningState.Fan
            : ThermostatRunningState.Idle;
    }

    /// <summary>Converts a CurrentLevel of the Level Control cluster, from 1 to 254, to a brightness from 0 to 1.</summary>
    public static decimal ToBrightness(byte level) => Math.Min(level, MaximumLevel) / (decimal)MaximumLevel;

    /// <summary>
    /// Converts a brightness from 0 to 1 to a level from 1 to 254, clamped to the light's MinLevel and MaxLevel. A
    /// MaxLevel of 0 counts as 1 and a MinLevel of 0 as 1, as level 0 is off; a MinLevel above MaxLevel gives MaxLevel.
    /// </summary>
    public static byte ToLevel(decimal brightness, byte? minLevel, byte? maxLevel)
    {
        var level = (int)Math.Round(Math.Clamp(brightness, 0m, 1m) * MaximumLevel, MidpointRounding.AwayFromZero);
        var maximum = Math.Clamp(maxLevel ?? MaximumLevel, (byte)1, MaximumLevel);
        var minimum = Math.Clamp(minLevel ?? 1, (byte)1, maximum);
        return (byte)Math.Clamp(level, minimum, maximum);
    }

    /// <summary>
    /// Converts a ColorTemperatureMireds to a color temperature from 0 (warm) to 1 (cool) over the light's physical range,
    /// clamped; null when the range is unknown or empty.
    /// </summary>
    public static decimal? ToColorTemperature(ushort mireds, ushort? physicalMinimum, ushort? physicalMaximum)
    {
        if (physicalMinimum is not { } minimum || physicalMaximum is not { } maximum || maximum <= minimum)
        {
            return null;
        }

        return Math.Clamp((maximum - mireds) / (decimal)(maximum - minimum), 0m, 1m);
    }

    /// <summary>Converts a color temperature from 0 (warm) to 1 (cool) to mireds within the light's physical range.</summary>
    public static ushort ToMireds(decimal colorTemperature, ushort physicalMinimum, ushort physicalMaximum)
        => (ushort)Math.Round(physicalMaximum - Math.Clamp(colorTemperature, 0m, 1m) * (physicalMaximum - physicalMinimum), MidpointRounding.AwayFromZero);

    /// <summary>Converts a hue in degrees and a saturation from 0 to 1 to a <c>#RRGGBB</c> color with full value.</summary>
    public static string FromHueSaturation(double hueDegrees, double saturation)
    {
        var sector = (hueDegrees % 360 + 360) % 360 / 60;
        var chroma = Math.Clamp(saturation, 0, 1);
        var secondary = chroma * (1 - Math.Abs(sector % 2 - 1));
        var minimum = 1 - chroma;
        var (red, green, blue) = (int)sector switch
        {
            0 => (chroma, secondary, 0d),
            1 => (secondary, chroma, 0d),
            2 => (0d, chroma, secondary),
            3 => (0d, secondary, chroma),
            4 => (secondary, 0d, chroma),
            _ => (chroma, 0d, secondary)
        };

        return ToHex(red + minimum, green + minimum, blue + minimum);
    }

    /// <summary>
    /// Converts CIE xy chromaticity, with luminance 1, to a <c>#RRGGBB</c> sRGB (D65) color scaled so that its largest
    /// channel is full.
    /// </summary>
    public static string FromXy(double x, double y)
    {
        if (y <= 0)
        {
            return "#000000";
        }

        var (cieX, cieZ) = (x / y, (1 - x - y) / y);
        var red = Math.Max(0, 3.2404542 * cieX - 1.5371385 - 0.4985314 * cieZ);
        var green = Math.Max(0, -0.9692660 * cieX + 1.8760108 + 0.0415560 * cieZ);
        var blue = Math.Max(0, 0.0556434 * cieX - 0.2040259 + 1.0572252 * cieZ);
        var maximum = Math.Max(red, Math.Max(green, blue));
        return maximum <= 0 ? "#000000" : ToHex(Compand(red / maximum), Compand(green / maximum), Compand(blue / maximum));
    }

    /// <summary>Converts a <c>#RRGGBB</c> color to a hue in degrees and a saturation from 0 to 1; the value is dropped.</summary>
    /// <exception cref="FormatException">The color is not <c>#RRGGBB</c>.</exception>
    public static (double HueDegrees, double Saturation) ToHueSaturation(string color)
    {
        var (red, green, blue) = ParseHex(color);
        var maximum = Math.Max(red, Math.Max(green, blue));
        var delta = maximum - Math.Min(red, Math.Min(green, blue));
        if (delta <= 0)
        {
            return (0, 0);
        }

        double hue;
        if (red >= green && red >= blue)
        {
            hue = 60 * ((green - blue) / delta % 6);
        }
        else if (green >= blue)
        {
            hue = 60 * ((blue - red) / delta + 2);
        }
        else
        {
            hue = 60 * ((red - green) / delta + 4);
        }

        return ((hue + 360) % 360, delta / maximum);
    }

    /// <summary>Converts a <c>#RRGGBB</c> sRGB (D65) color to CIE xy chromaticity; black gives the white point.</summary>
    /// <exception cref="FormatException">The color is not <c>#RRGGBB</c>.</exception>
    public static (double X, double Y) ToXy(string color)
    {
        var (red, green, blue) = ParseHex(color);
        (red, green, blue) = (Expand(red), Expand(green), Expand(blue));
        var cieX = 0.4124564 * red + 0.3575761 * green + 0.1804375 * blue;
        var cieY = 0.2126729 * red + 0.7151522 * green + 0.0721750 * blue;
        var cieZ = 0.0193339 * red + 0.1191920 * green + 0.9503041 * blue;
        var sum = cieX + cieY + cieZ;
        return sum <= 0 ? (WhitePointX, WhitePointY) : (cieX / sum, cieY / sum);
    }

    /// <summary>Converts a CurrentHue of the Color Control cluster, from 0 to 254, to degrees.</summary>
    public static double FromHue(byte hue) => hue * 360.0 / MaximumLevel;

    /// <summary>Converts an EnhancedCurrentHue of the Color Control cluster, in 1/65536 of a turn, to degrees.</summary>
    public static double FromEnhancedHue(ushort enhancedHue) => enhancedHue * 360.0 / 65536;

    /// <summary>Converts a CurrentSaturation of the Color Control cluster, from 0 to 254, to a saturation from 0 to 1.</summary>
    public static double FromSaturation(byte saturation) => saturation / (double)MaximumLevel;

    /// <summary>Converts a hue in degrees, from 0 to 360, to a hue of the Color Control cluster, from 0 to 254.</summary>
    public static int ToHue(double hueDegrees) => (int)Math.Round(Math.Clamp(hueDegrees, 0, 360) * MaximumLevel / 360, MidpointRounding.AwayFromZero);

    /// <summary>Converts a saturation from 0 to 1 to a saturation of the Color Control cluster, from 0 to 254.</summary>
    public static int ToSaturation(double saturation) => (int)Math.Round(Math.Clamp(saturation, 0, 1) * MaximumLevel, MidpointRounding.AwayFromZero);

    /// <summary>Converts a CurrentX or CurrentY value to a chromaticity from 0 to 1.</summary>
    public static double FromChromaticity(ushort value) => value / 65536.0;

    /// <summary>Converts a chromaticity from 0 to 1 to a CurrentX or CurrentY value.</summary>
    public static ushort ToChromaticity(double value) => (ushort)Math.Clamp(Math.Round(value * 65536), 0, MaximumChromaticity);

    private static (double Red, double Green, double Blue) ParseHex(string color)
    {
        if (color is not { Length: 7 } || color[0] != '#' ||
            !int.TryParse(color.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
        {
            throw new FormatException($"'{color}' is not a color of the form #RRGGBB.");
        }

        return (((rgb >> 16) & 0xFF) / 255.0, ((rgb >> 8) & 0xFF) / 255.0, (rgb & 0xFF) / 255.0);
    }

    private static string ToHex(double red, double green, double blue)
        => string.Create(CultureInfo.InvariantCulture, $"#{ToByte(red):X2}{ToByte(green):X2}{ToByte(blue):X2}");

    private static int ToByte(double channel) => (int)Math.Round(Math.Clamp(channel, 0, 1) * 255);

    /// <summary>Converts an energy measurement, whose struct field is in mWh like every struct field, to Wh.</summary>
    public static decimal? ToWattHours(ElectricalEnergyMeasurement.EnergyMeasurementStruct? measurement)
        => measurement is null ? null : measurement.Energy / 1000m;

    /// <summary>
    /// Gets the strongest RSSI in dBm among the neighbors that are not children of the node: for a minimal or sleepy end
    /// device the link to its parent, for a router or a full end device the strongest link to a neighbor router. A
    /// neighbor counts with its average RSSI, else its last RSSI; null when no such neighbor reports one.
    /// </summary>
    public static int? ToSignalStrength(IReadOnlyList<ThreadNetworkDiagnostics.NeighborTableStruct>? neighbors)
    {
        if (neighbors is null)
        {
            return null;
        }

        int? strongest = null;
        for (var i = 0; i < neighbors.Count; i++)
        {
            var neighbor = neighbors[i];
            if (neighbor.IsChild)
            {
                continue;
            }

            var rssi = Measured(neighbor.AverageRssi) ?? Measured(neighbor.LastRssi);
            if (rssi is not null && (strongest is null || rssi > strongest))
            {
                strongest = rssi;
            }
        }

        return strongest;
    }

    // An RSSI is never positive; OpenThread reports 127 for a value it has not measured.
    private static sbyte? Measured(sbyte? rssi) => rssi <= 0 ? rssi : null;

    private static double Compand(double linear) => linear <= 0.0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - 0.055;

    private static double Expand(double companded) => companded <= 0.04045 ? companded / 12.92 : Math.Pow((companded + 0.055) / 1.055, 2.4);
}
