using System.Globalization;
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
            var registerAttribute = SunSpecDynamicProperties.CreateRegisterAttribute(map, offset, scaleFactorProperty, definition.WordOrder, isReadOnly: true);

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

            var filter = options is { Minimum: not null } or { Maximum: not null } ? CreateRangeFilter(options, map) : null;
            SunSpecDynamicProperties.AddValueProperty(registered, point.Name, map.PropertyType, null, attributes, filter);
        }
    }

    // Ranges compare the raw value: the property value divided by the point's static scale (unit conversion and fixed sf).
    private static Func<object?, object?> CreateRangeFilter(SunSpecBlockPointOptions options, SunSpecPointMap map)
    {
        var divisor = map.Kind == SunSpecValueKind.Number && map.Scale != 0m ? map.Scale : 1m;
        return value =>
        {
            if (value is null)
            {
                return null;
            }

            var raw = Convert.ToDecimal(value, CultureInfo.InvariantCulture) / divisor;
            return raw < options.Minimum || raw > options.Maximum ? null : value;
        };
    }
}
