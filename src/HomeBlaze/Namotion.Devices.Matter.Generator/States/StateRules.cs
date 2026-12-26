using Namotion.Matter.Generator.Model;
using Namotion.Matter.Generator.Model.Types;

namespace Namotion.Devices.Matter.Generator.States;

/// <summary>
/// Decides which generated attributes are state and which attributes and command fields have a HomeBlaze unit, from
/// the lists of <c>states.json</c>. The code writer and the tests use it as the one place of these rules.
/// </summary>
public sealed class StateRules
{
    /// <summary>The name of the conversion that reads an illuminance in 10,000 × log10(lux) + 1 as lux.</summary>
    public const string LogLux = "LogLux";

    // The integer types whose values fit the long that MatterCluster.ToWire converts to and from.
    private static readonly HashSet<PrimitiveType> IntegerPrimitives =
    [
        PrimitiveType.UInt8, PrimitiveType.UInt16, PrimitiveType.UInt32, PrimitiveType.Int8, PrimitiveType.Int16, PrimitiveType.Int32, PrimitiveType.Int64
    ];

    // The wire types whose range is narrower than their C# type, whose MinValue and MaxValue the generated range check uses.
    private static readonly HashSet<string> NarrowIntegerTypes = new(StringComparer.Ordinal) { "int24", "uint24", "int40", "int48", "int56" };

    private readonly Dictionary<string, UnitConversion> _semanticUnits;
    private readonly Dictionary<string, UnitConversion> _scales;

    /// <summary>Creates the rules for the clusters and checks the lists against them.</summary>
    /// <exception cref="InvalidDataException">An entry names nothing, contradicts another entry or cannot convert the value it names.</exception>
    public StateRules(IReadOnlyList<ClusterDefinition> clusters, StateLists lists)
    {
        _semanticUnits = lists.SemanticUnits.ToDictionary(
            entry => entry.Key, entry => CreateConversion($"The semantic unit '{entry.Key}'", entry.Value), StringComparer.Ordinal);
        _scales = lists.Scales.ToDictionary(
            entry => entry.Key, entry => CreateConversion($"The scale '{entry.Key}'", entry.Value), StringComparer.Ordinal);
        Validate(clusters);
    }

    /// <summary>Gets how an attribute is state, or null when its property gets no <c>[State]</c>.</summary>
    public StateInfo? Classify(ClusterDefinition cluster, AttributeDefinition attribute)
        => GetConversion(cluster, attribute) is { } conversion ? new StateInfo(conversion) : null;

    /// <summary>Gets the unit of an attribute, or null when it stays in specification units.</summary>
    public UnitConversion? GetConversion(ClusterDefinition cluster, AttributeDefinition attribute)
        => GetConversion($"{cluster.Name}.{attribute.Name}", attribute.Type);

    /// <summary>Gets the unit of a field of a request command, or null when it has no parameter or its parameter has no unit.</summary>
    public UnitConversion? GetConversion(ClusterDefinition cluster, CommandDefinition command, FieldDefinition field)
        => SubjectTypes.HasFieldByFieldForm(command) ? GetConversion($"{cluster.Name}.{command.Name}.{field.Name}", field.Type) : null;

    private UnitConversion? GetConversion(string name, TypeReference type)
        => _scales.GetValueOrDefault(name) ?? (type.Kind == TypeKind.Primitive ? _semanticUnits.GetValueOrDefault(type.Name) : null);

    private static UnitConversion CreateConversion(string description, UnitScale scale)
    {
        if (scale.Conversion is { } conversion)
        {
            if (conversion != LogLux)
            {
                throw new InvalidDataException($"{description} has the unknown conversion '{conversion}'.");
            }

            return scale.Factor is null
                ? new UnitConversion(scale.Unit, 1, IsLogLux: true)
                : throw new InvalidDataException($"{description} has both a factor and a conversion.");
        }

        var factor = scale.Factor ?? 1;
        return factor > 0 && (IsInteger(factor) || IsInteger(1 / factor))
            ? new UnitConversion(scale.Unit, factor, IsLogLux: false)
            : throw new InvalidDataException($"{description} has the factor {factor}, which is neither an integer nor 1 divided by an integer.");
    }

    private static bool IsInteger(decimal value) => value == decimal.Truncate(value);

    private void Validate(IReadOnlyList<ClusterDefinition> clusters)
    {
        // A field of a command with only the method that takes its payload class gets no parameter to convert.
        var elements = clusters
            .SelectMany(cluster => cluster.Attributes
                .Select(attribute => (Name: $"{cluster.Name}.{attribute.Name}", attribute.Type, IsWritten: attribute.IsWritable, HasParameter: true))
                .Concat(cluster.Commands.Where(command => command.IsRequest).SelectMany(command => command.Fields
                    .Select(field => (Name: $"{cluster.Name}.{command.Name}.{field.Name}", field.Type, IsWritten: true, HasParameter: SubjectTypes.HasFieldByFieldForm(command))))))
            .ToArray();

        foreach (var (type, conversion) in _semanticUnits)
        {
            var description = $"The semantic unit '{type}'";
            var matches = elements.Where(element => element.HasParameter && element.Type is { Kind: TypeKind.Primitive } && element.Type.Name == type).ToArray();
            if (matches.Length == 0)
            {
                throw new InvalidDataException($"{description} matches no attribute or command field.");
            }

            foreach (var match in matches)
            {
                CheckTarget(description, match, conversion);
            }
        }

        var elementsByName = elements.ToDictionary(element => element.Name, StringComparer.Ordinal);
        foreach (var (name, conversion) in _scales)
        {
            var description = $"The scale '{name}'";
            if (!elementsByName.TryGetValue(name, out var element))
            {
                throw new InvalidDataException($"{description} names no attribute or command field.");
            }

            if (!element.HasParameter)
            {
                throw new InvalidDataException($"{description} names a field of a command that has only the method that takes its payload class, which stays in specification units.");
            }

            if (element.Type.Kind == TypeKind.Primitive && _semanticUnits.ContainsKey(element.Type.Name))
            {
                throw new InvalidDataException($"{description} is of the type '{element.Type.Name}', which has a semantic unit.");
            }

            CheckTarget(description, element, conversion);
        }
    }

    private static void CheckTarget(string description, (string Name, TypeReference Type, bool IsWritten, bool HasParameter) element, UnitConversion conversion)
    {
        if (element.Type.Kind != TypeKind.Primitive || !IntegerPrimitives.Contains(element.Type.Primitive))
        {
            throw new InvalidDataException(
                $"{description} applies to {element.Name} of the type '{element.Type.Name}', which is not a signed integer or an unsigned integer of up to 32 bits.");
        }

        if (conversion.IsLogLux)
        {
            CheckLogLux(description, element);
        }

        if (!element.IsWritten || !conversion.IsDecimal)
        {
            return;
        }

        // A write divides by an integer factor, which leaves a fraction of a wire step that decimal cannot hold exactly.
        if (conversion.Factor > 1)
        {
            throw new InvalidDataException($"{description} multiplies {element.Name} by {conversion.Step}, which applies to attributes that are not writable only.");
        }

        if (NarrowIntegerTypes.Contains(element.Type.Name))
        {
            throw new InvalidDataException(
                $"{description} converts {element.Name}, which is written and of the type '{element.Type.Name}', whose range is narrower than its C# type.");
        }
    }

    private static void CheckLogLux(string description, (string Name, TypeReference Type, bool IsWritten, bool HasParameter) element)
    {
        if (element.IsWritten)
        {
            throw new InvalidDataException($"{description} converts {element.Name} with {LogLux}, which applies to attributes that are not writable only.");
        }

        if (element.Type.Primitive != PrimitiveType.UInt16)
        {
            throw new InvalidDataException($"{description} converts {element.Name} with {LogLux}, which needs the wire type uint16, not '{element.Type.Name}'.");
        }
    }
}
