using System.Text.Json;
using System.Text.RegularExpressions;
using Namotion.Devices.SunSpec.Definitions;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// Parses and validates vendor block definitions.
/// </summary>
internal static partial class SunSpecBlockDefinitions
{
    /// <summary>
    /// Gets the member names of the block subject, which a point must not use.
    /// </summary>
    public static IReadOnlySet<string> ReservedPropertyNames { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "Name", "DefinitionName", "BaseAddress", "UnitId", "Title", "State", "StateMessage"
    };

    /// <summary>
    /// Parses and validates a block definition.
    /// </summary>
    /// <exception cref="JsonException">The JSON is invalid or the definition is malformed.</exception>
    /// <exception cref="InvalidDataException">A point cannot be mapped or an option does not fit its point.</exception>
    public static SunSpecBlockDefinition Parse(Stream stream)
    {
        var definition = JsonSerializer.Deserialize(stream, SunSpecBlockDefinitionJsonContext.Default.SunSpecBlockDefinition)
            ?? throw new JsonException("The block definition is empty.");

        Validate(definition);
        return definition;
    }

    [GeneratedRegex("^[a-z0-9_]+$")]
    private static partial Regex NamePattern();

    private static void Validate(SunSpecBlockDefinition definition)
    {
        if (!NamePattern().IsMatch(definition.Name))
        {
            throw new JsonException($"The block name '{definition.Name}' must use lowercase letters, digits and underscores only.");
        }

        if (definition.Id is not null)
        {
            throw new JsonException($"The block {definition.Name} must not have an id; blocks have no model ID register.");
        }

        if (definition.Group.Groups.Count > 0)
        {
            throw new JsonException($"The block {definition.Name} must not have nested groups.");
        }

        if (definition.Length > 0xFFFF)
        {
            throw new JsonException($"The block {definition.Name} is longer than 65535 registers.");
        }

        var points = ValidatePoints(definition);
        ValidatePointOptions(definition, points);
    }

    private static Dictionary<string, SunSpecPointDefinition> ValidatePoints(SunSpecBlockDefinition definition)
    {
        var points = new Dictionary<string, SunSpecPointDefinition>(StringComparer.Ordinal);
        foreach (var point in definition.Group.Points)
        {
            if (point.Type == "pad")
            {
                continue;
            }

            if (!points.TryAdd(point.Name, point))
            {
                throw new JsonException($"The point {point.Name} of block {definition.Name} is defined twice.");
            }

            if (ReservedPropertyNames.Contains(point.Name))
            {
                throw new JsonException($"The point name {point.Name} of block {definition.Name} is reserved.");
            }

            // Throws InvalidDataException for unknown types and wrong sizes.
            SunSpecPointMapping.TryMap(point);
        }

        return points;
    }

    private static void ValidatePointOptions(SunSpecBlockDefinition definition, Dictionary<string, SunSpecPointDefinition> points)
    {
        foreach (var (name, options) in definition.PointOptions)
        {
            if (!points.TryGetValue(name, out var point) || SunSpecPointMapping.TryMap(point) is not { } map)
            {
                throw new JsonException($"The point options of block {definition.Name} name the unknown point {name}.");
            }

            var hasRange = options.Minimum is not null || options.Maximum is not null;
            if (hasRange && map.Kind is not (SunSpecValueKind.Number or SunSpecValueKind.Integer))
            {
                throw new InvalidDataException($"The point {name} of block {definition.Name} cannot have a range.");
            }

            var isInteger = map.RawType != typeof(float) && map.RawType != typeof(string);
            if (options.IsCumulative && !isInteger)
            {
                throw new InvalidDataException($"The point {name} of block {definition.Name} cannot be cumulative.");
            }
        }
    }
}
