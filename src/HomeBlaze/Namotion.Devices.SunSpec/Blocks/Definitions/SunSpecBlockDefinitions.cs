using System.Text.Json;
using System.Text.RegularExpressions;
using Namotion.Devices.SunSpec.Definitions;
using Namotion.Devices.SunSpec.Discovery;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// Parses and validates vendor block definitions.
/// </summary>
internal static partial class SunSpecBlockDefinitions
{
    private const string ResourcePrefix = "SunSpecBlocks/";
    private const int MaximumLength = 0xFFFF;

    // The member names of SunSpecBlock, which a point must not use.
    private static readonly HashSet<string> ReservedPropertyNames = new(StringComparer.Ordinal)
    {
        "Name", "DefinitionName", "BaseAddress", "UnitId", "Title", "State", "StateMessage"
    };

    private static readonly Lazy<IReadOnlyDictionary<string, SunSpecBlockDefinition>> BuiltIn = new(LoadBuiltIn);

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

    /// <summary>
    /// Gets the embedded block definitions by name, parsed once.
    /// </summary>
    public static IReadOnlyDictionary<string, SunSpecBlockDefinition> GetBuiltIn() => BuiltIn.Value;

    private static IReadOnlyDictionary<string, SunSpecBlockDefinition> LoadBuiltIn()
    {
        var assembly = typeof(SunSpecBlockDefinitions).Assembly;
        var definitions = new Dictionary<string, SunSpecBlockDefinition>(StringComparer.Ordinal);
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(resource)!;
            var definition = Parse(stream);
            definitions.Add(definition.Name, definition);
        }

        return definitions;
    }

    [GeneratedRegex(@"^[a-z0-9_]+\z")]
    private static partial Regex NamePattern();

    private static void Validate(SunSpecBlockDefinition definition)
    {
        ValidateNoNullElements(definition);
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

        if (!Enum.IsDefined(definition.WordOrder))
        {
            throw new JsonException($"The word order {(int)definition.WordOrder} of block {definition.Name} is not valid.");
        }

        var points = ValidatePoints(definition);
        ValidateGuard(definition, points);
        ValidateAddresses(definition);
        ValidatePointOptions(definition, points);
    }

    // RespectNullableAnnotations does not cover collection elements, so null points, symbols, groups and point options
    // are rejected here.
    private static void ValidateNoNullElements(SunSpecBlockDefinition definition)
    {
        if (definition.Group.Points.Any(point => point is null || point.Symbols.Any(symbol => symbol is null)) ||
            definition.Group.Groups.Any(group => group is null) ||
            definition.PointOptions.Values.Any(options => options is null))
        {
            throw new JsonException($"The block {definition.Name} has a null point, symbol, group or point option.");
        }
    }

    private static Dictionary<string, SunSpecPointDefinition> ValidatePoints(SunSpecBlockDefinition definition)
    {
        // Sizes are validated before Length is computed, so the sum can neither be wrong, zero nor overflow.
        long length = 0;
        foreach (var point in definition.Group.Points)
        {
            if (point.Size < 1)
            {
                throw new JsonException($"The point {point.Name} of block {definition.Name} must have a size of at least 1.");
            }

            length += point.Size;
            if (length > MaximumLength)
            {
                throw new JsonException($"The block {definition.Name} is longer than {MaximumLength} registers.");
            }
        }

        var points = new Dictionary<string, SunSpecPointDefinition>(StringComparer.Ordinal);
        var hasReadablePoint = false;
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
            hasReadablePoint |= SunSpecPointMapping.TryMap(point) is not null;
        }

        // A block without a readable point has no read ranges, so its probe could never succeed.
        if (!hasReadablePoint)
        {
            throw new JsonException($"The block {definition.Name} has no readable point.");
        }

        ValidateScaleFactors(definition, points);

        return points;
    }

    private static void ValidateScaleFactors(SunSpecBlockDefinition definition, Dictionary<string, SunSpecPointDefinition> points)
    {
        foreach (var point in points.Values)
        {
            if (point.ScaleFactor.PointName is { } scaleFactorName &&
                !(points.TryGetValue(scaleFactorName, out var scaleFactor) && scaleFactor.Type == "sunssf"))
            {
                throw new JsonException($"The point {point.Name} of block {definition.Name} names the scale factor {scaleFactorName}, which is not a sunssf point of the block.");
            }
        }
    }

    private static void ValidateGuard(SunSpecBlockDefinition definition, Dictionary<string, SunSpecPointDefinition> points)
    {
        // Pads are not in points, so a guard naming one fails here too.
        if (definition.Guard is { } guard &&
            !(points.TryGetValue(guard, out var point) && SunSpecPointMapping.TryMap(point) is not null))
        {
            throw new JsonException($"The guard {guard} of block {definition.Name} is not a readable point of the block.");
        }
    }

    private static void ValidateAddresses(SunSpecBlockDefinition definition)
    {
        var length = definition.Length;
        var seen = new HashSet<int>();
        foreach (var address in definition.Addresses)
        {
            if (address < 0 || (long)address + length > SunSpecChainReader.AddressCount)
            {
                throw new JsonException($"The address {address} of block {definition.Name} is outside the register range 0 to 65535 for a block of {length} registers.");
            }

            if (!seen.Add(address))
            {
                throw new JsonException($"The address {address} of block {definition.Name} is listed twice.");
            }
        }
    }

    private static void ValidatePointOptions(SunSpecBlockDefinition definition, Dictionary<string, SunSpecPointDefinition> points)
    {
        foreach (var (name, options) in definition.PointOptions)
        {
            if (!points.TryGetValue(name, out var point) || SunSpecPointMapping.TryMap(point) is not { } map)
            {
                throw new JsonException($"The point options of block {definition.Name} name the unknown point {name}.");
            }

            ValidatePointOption(definition, name, options, point, map);
        }
    }

    private static void ValidatePointOption(SunSpecBlockDefinition definition, string name, SunSpecBlockPointOptions options, SunSpecPointDefinition point, SunSpecPointMap map)
    {
        if (options.Minimum > options.Maximum)
        {
            throw new JsonException($"The point {name} of block {definition.Name} has a minimum greater than its maximum.");
        }

        ValidateRange(definition, name, options, point, map);

        // Only integer counters accumulate, also of durations; an enum, a bitfield or a scale factor has no meaningful running total.
        var isIntegerNumber = map.Kind is (SunSpecValueKind.Number or SunSpecValueKind.Integer or SunSpecValueKind.Duration) && map.RawType != typeof(float);
        if (options.IsCumulative && !isIntegerNumber)
        {
            throw new InvalidDataException($"The point {name} of block {definition.Name} cannot be cumulative.");
        }
    }

    private static void ValidateRange(SunSpecBlockDefinition definition, string name, SunSpecBlockPointOptions options, SunSpecPointDefinition point, SunSpecPointMap map)
    {
        if (options.Minimum is null && options.Maximum is null)
        {
            return;
        }

        if (point.ScaleFactor.PointName is not null)
        {
            throw new JsonException($"The point {name} of block {definition.Name} has a scale factor and cannot have a range.");
        }

        if (map.Kind is not (SunSpecValueKind.Number or SunSpecValueKind.Integer))
        {
            throw new InvalidDataException($"The point {name} of block {definition.Name} cannot have a range.");
        }
    }
}
