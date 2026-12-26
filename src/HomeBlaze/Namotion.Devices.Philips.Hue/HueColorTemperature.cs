using HueApi.Models;

namespace Namotion.Devices.Philips.Hue;

/// <summary>
/// Converts between the Hue mirek and the color temperature of <c>IColorTemperatureState</c>, from 0 (warm, the
/// largest mirek) to 1 (cool, the smallest mirek).
/// </summary>
internal static class HueColorTemperature
{
    public static decimal? FromMirek(int? mirek, MirekSchema schema)
    {
        var range = schema.MirekMaximum - schema.MirekMinimum;
        return mirek is { } value && range > 0
            ? Math.Clamp((schema.MirekMaximum - value) / (decimal)range, 0m, 1m)
            : null;
    }

    public static int ToMirek(decimal colorTemperature, MirekSchema schema)
        => (int)Math.Round(schema.MirekMaximum - Math.Clamp(colorTemperature, 0m, 1m) * (schema.MirekMaximum - schema.MirekMinimum), MidpointRounding.AwayFromZero);
}
