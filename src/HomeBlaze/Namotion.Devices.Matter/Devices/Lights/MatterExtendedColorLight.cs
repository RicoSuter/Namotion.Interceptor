using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Devices.Light;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter.Devices.Lights;

/// <summary>
/// An Extended Color Light (0x010D): a color temperature light with color, which reads null while the light is in color
/// temperature mode. Its color temperature reads null when its Color Control cluster lacks the feature.
/// </summary>
[InterceptorSubject]
public partial class MatterExtendedColorLight : MatterColorTemperatureLight, IColorState, IColorController
{
    internal MatterExtendedColorLight(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public string? Color => ColorControlCluster is { } color ? GetColor(color) : null;

    /// <summary>
    /// Sets the color, also while the light is off: as chromaticity when the light has the XY feature, else as hue and
    /// saturation.
    /// </summary>
    /// <exception cref="InvalidOperationException">The device is not connected, or the controller is not connected or its connection ended.</exception>
    /// <exception cref="NotSupportedException">The light has no color.</exception>
    /// <exception cref="FormatException">The color is not <c>#RRGGBB</c>.</exception>
    [Operation(Title = "Set color")]
    public Task SetColorAsync(string color, CancellationToken cancellationToken)
    {
        var colorControl = RequireCluster<ColorControlCluster>(ColorControl.Id);
        if (colorControl.HasFeature((uint)ColorControl.Feature.Xy))
        {
            var (x, y) = MatterConversions.ToXy(color);
            return colorControl.MoveToColorAsync(MatterConversions.ToChromaticity(x), MatterConversions.ToChromaticity(y), 0, ColorOptions, ColorOptions, cancellationToken);
        }

        if (colorControl.HasFeature((uint)ColorControl.Feature.HueSaturation))
        {
            var (hue, saturation) = MatterConversions.ToHueSaturation(color);
            return colorControl.MoveToHueAndSaturationAsync(
                MatterConversions.ToHue(hue), MatterConversions.ToSaturation(saturation), 0, ColorOptions, ColorOptions, cancellationToken);
        }

        throw new NotSupportedException("The light has no color.");
    }

    private static string? GetColor(ColorControlCluster color) => GetColorMode(color) switch
    {
        ColorControl.EnhancedColorModeEnum.CurrentHueAndCurrentSaturation when color is { CurrentHue: { } hue, CurrentSaturation: { } saturation }
            => MatterConversions.FromHueSaturation(MatterConversions.FromHue(hue), MatterConversions.FromSaturation(saturation)),
        ColorControl.EnhancedColorModeEnum.EnhancedCurrentHueAndCurrentSaturation when color is { EnhancedCurrentHue: { } hue, CurrentSaturation: { } saturation }
            => MatterConversions.FromHueSaturation(MatterConversions.FromEnhancedHue(hue), MatterConversions.FromSaturation(saturation)),
        ColorControl.EnhancedColorModeEnum.CurrentXAndCurrentY when color is { CurrentX: { } x, CurrentY: { } y }
            => MatterConversions.FromXy(MatterConversions.FromChromaticity(x), MatterConversions.FromChromaticity(y)),
        _ => null
    };
}
