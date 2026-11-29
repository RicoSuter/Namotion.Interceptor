using HomeBlaze.Abstractions.Devices.Light;
using Namotion.Devices.Matter.Clusters;
using Namotion.Interceptor.Attributes;
using Namotion.Matter.Clusters;

namespace Namotion.Devices.Matter;

/// <summary>
/// An On/Off, Dimmable, Color Temperature or Extended Color Light. A capability whose cluster or feature the light
/// lacks reads null, and its method throws <see cref="NotSupportedException"/>.
/// </summary>
[InterceptorSubject]
public partial class MatterLight : MatterDevice,
    ILightbulb,
    IBrightnessState,
    IBrightnessController,
    IColorState,
    IColorController,
    IColorTemperatureState,
    IColorTemperatureController
{
    internal MatterLight(MatterNode node, MatterDevice? parent, ushort endpoint, IReadOnlyList<uint> deviceTypes)
        : base(node, parent, endpoint, deviceTypes)
    {
    }

    [Derived]
    public bool? IsOn => OnOffCluster?.OnOff;

    [Derived]
    public decimal? Lumen => null;

    [Derived]
    public decimal? Brightness => LevelControlCluster?.CurrentLevel is { } level ? MatterConversions.ToBrightness(level) : null;

    [Derived]
    public decimal? ColorTemperature => ColorControlCluster is { } color && GetColorMode(color) == ColorControl.EnhancedColorModeEnum.ColorTemperatureMireds &&
                                        color.ColorTemperatureMireds is { } mireds
        ? MatterConversions.ToColorTemperature(mireds, color.ColorTempPhysicalMinMireds, color.ColorTempPhysicalMaxMireds)
        : null;

    [Derived]
    public string? Color => ColorControlCluster is { } color ? GetColor(color) : null;

    private OnOffCluster? OnOffCluster => GetCluster<OnOffCluster>(OnOff.Id);

    private LevelControlCluster? LevelControlCluster => GetCluster<LevelControlCluster>(LevelControl.Id);

    private ColorControlCluster? ColorControlCluster => GetCluster<ColorControlCluster>(ColorControl.Id);

    public Task TurnOnAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OnAsync(cancellationToken);

    public Task TurnOffAsync(CancellationToken cancellationToken) => RequireCluster<OnOffCluster>(OnOff.Id).OffAsync(cancellationToken);

    /// <summary>Sets the brightness; 0 turns the light off, any other value turns it on at the level clamped to its range.</summary>
    public Task SetBrightnessAsync(decimal brightness, CancellationToken cancellationToken)
    {
        if (brightness <= 0)
        {
            return TurnOffAsync(cancellationToken);
        }

        var levelControl = RequireCluster<LevelControlCluster>(LevelControl.Id);
        var level = MatterConversions.ToLevel(brightness, levelControl.MinLevel, levelControl.MaxLevel);
        return levelControl.MoveToLevelWithOnOffAsync(level, null, default, default, cancellationToken);
    }

    public Task SetColorTemperatureAsync(decimal colorTemperature, CancellationToken cancellationToken)
    {
        var color = ColorControlCluster;
        if (color is null || !color.HasFeature((uint)ColorControl.Feature.ColorTemperature) ||
            color.ColorTempPhysicalMinMireds is not { } minimum || color.ColorTempPhysicalMaxMireds is not { } maximum)
        {
            throw new NotSupportedException("The light has no color temperature.");
        }

        var mireds = MatterConversions.ToMireds(colorTemperature, minimum, maximum);
        return color.MoveToColorTemperatureAsync(mireds, 0, default, default, cancellationToken);
    }

    public Task SetColorAsync(string color, CancellationToken cancellationToken)
    {
        var colorControl = RequireCluster<ColorControlCluster>(ColorControl.Id);
        if (colorControl.HasFeature((uint)ColorControl.Feature.Xy))
        {
            var (x, y) = MatterConversions.ToXy(color);
            return colorControl.MoveToColorAsync(MatterConversions.ToChromaticity(x), MatterConversions.ToChromaticity(y), 0, default, default, cancellationToken);
        }

        if (colorControl.HasFeature((uint)ColorControl.Feature.HueSaturation))
        {
            var (hue, saturation) = MatterConversions.ToHueSaturation(color);
            return colorControl.MoveToHueAndSaturationAsync(
                MatterConversions.ToHue(hue), MatterConversions.ToSaturation(saturation), 0, default, default, cancellationToken);
        }

        throw new NotSupportedException("The light has no color.");
    }

    private static ColorControl.EnhancedColorModeEnum? GetColorMode(ColorControlCluster color)
        => color.EnhancedColorMode ?? (ColorControl.EnhancedColorModeEnum?)color.ColorMode;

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
