using Namotion.Devices.SunSpec.Blocks.Definitions;
using Namotion.Devices.SunSpec.Definitions;
using Namotion.Devices.SunSpec.Models;
using Namotion.Interceptor.Registry;

namespace Namotion.Devices.SunSpec.Blocks;

/// <summary>
/// Adds the read-only point properties of a block.
/// </summary>
internal static class SunSpecBlockProperties
{
    /// <exception cref="InvalidOperationException">The block is not attached to a subject graph with a registry.</exception>
    public static void AddProperties(SunSpecBlock block)
    {
        var registered = block.TryGetRegisteredSubject()
            ?? throw new InvalidOperationException("The block is not attached to a subject graph with a registry.");

        var definition = block.GetDefinition();
        var points = SunSpecPointMapping.GetPropertyPoints(definition.Group, isTopLevel: false);
        var pointNames = points.Select(point => point.Point.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var (point, offset, map) in points)
        {
            definition.PointOptions.TryGetValue(point.Name, out var options);
            var scaleFactorProperty = map.ScaleFactorPointName is { } name && pointNames.Contains(name) ? name : null;
            var unitFactor = map.Kind == SunSpecValueKind.Number ? SunSpecPointMapping.GetUnitFactor(point.Units) : 1m;
            var registerAttribute = SunSpecDynamicProperties.CreateRegisterAttribute(
                map, offset, scaleFactorProperty, definition.WordOrder, isReadOnly: true,
                minimum: ToBound(options?.Minimum, unitFactor), maximum: ToBound(options?.Maximum, unitFactor));

            Attribute[] attributes;
            if (map.Kind == SunSpecValueKind.ScaleFactor)
            {
                attributes = [registerAttribute];
            }
            else
            {
                var stateAttribute = SunSpecDynamicProperties.CreateStateAttribute(map);
                if (options?.IsCumulative == true)
                {
                    stateAttribute.IsCumulative = true;
                }

                attributes = [registerAttribute, stateAttribute];
            }

            SunSpecDynamicProperties.AddValueProperty(registered, point.Name, map.PropertyType, null, attributes);
        }
    }

    // Options are in the point's own unit (0 to 100 for "%"), the property in its converted unit (0 to 1).
    private static double ToBound(decimal? option, decimal unitFactor)
        => option is { } value ? (double)(value * unitFactor) : double.NaN;
}
