using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Light;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Lights;

/// <summary>
/// A Color Temperature Light (0x010C): a dimmable light with color temperature, which reads null while the light is in
/// another color mode or its Color Control cluster lacks the ColorTemperature feature.
/// </summary>
[InterceptorSubject]
public partial class MatterColorTemperatureLight : MatterDimmableLight, IColorTemperatureState, IColorTemperatureController
{
    internal MatterColorTemperatureLight(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    /// <summary>
    /// The options of a color command: applied also while the light is off, so the light shows the color at the next
    /// turn-on, as brightness is the level it turns on at.
    /// </summary>
    private protected const ColorControl.OptionsBitmap ColorOptions = ColorControl.OptionsBitmap.ExecuteIfOff;

    [Derived]
    public decimal? ColorTemperature => ColorControlCluster is { } color ? GetColorTemperature(color) : null;

    private protected ColorControlCluster? ColorControlCluster => GetCluster<ColorControlCluster>(ColorControl.Id);

    /// <summary>
    /// Sets the color temperature from 0 (warm) to 1 (cool) over the light's physical range, also while the light is off.
    /// </summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The light has no color temperature.</exception>
    [Operation(Title = "Set color temperature")]
    public Task SetColorTemperatureAsync(decimal colorTemperature, CancellationToken cancellationToken)
    {
        var color = RequireCluster<ColorControlCluster>(ColorControl.Id);
        if (!color.HasFeature((uint)ColorControl.Feature.ColorTemperature) ||
            color.ColorTempPhysicalMinMireds is not { } minimum || color.ColorTempPhysicalMaxMireds is not { } maximum)
        {
            throw new NotSupportedException("The light has no color temperature.");
        }

        var mireds = MatterConversions.ToMireds(colorTemperature, minimum, maximum);
        return color.MoveToColorTemperatureAsync(mireds, 0, ColorOptions, ColorOptions, cancellationToken);
    }

    private static decimal? GetColorTemperature(ColorControlCluster color)
        => color.HasFeature((uint)ColorControl.Feature.ColorTemperature) &&
           GetColorMode(color) == ColorControl.EnhancedColorModeEnum.ColorTemperatureMireds &&
           color.ColorTemperatureMireds is { } mireds
            ? MatterConversions.ToColorTemperature(mireds, color.ColorTempPhysicalMinMireds, color.ColorTempPhysicalMaxMireds)
            : null;

    /// <summary>Gets the color mode, from EnhancedColorMode when the light reports it.</summary>
    private protected static ColorControl.EnhancedColorModeEnum? GetColorMode(ColorControlCluster color)
        => color.EnhancedColorMode ?? (ColorControl.EnhancedColorModeEnum?)color.ColorMode;
}
