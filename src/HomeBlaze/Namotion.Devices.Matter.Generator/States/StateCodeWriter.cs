using HomeBlaze.Abstractions.Attributes;
using Namotion.Matter.Generator;
using Namotion.Matter.Generator.Model;

namespace Namotion.Devices.Matter.Generator.States;

/// <summary>
/// Writes the state and unit parts of the generated cluster subjects: the <c>[State]</c> and <c>[OperationParameter]</c>
/// attributes, the unit in an attribute's summary and the conversion of a value in a HomeBlaze unit to its wire value.
/// </summary>
internal static class StateCodeWriter
{
    /// <summary>Gets what the summary of an attribute adds for its unit, such as <c> in the HomeBlaze unit Volt</c>, or nothing for a value in specification units.</summary>
    public static string GetUnitSummary(UnitConversion? unit) => unit switch
    {
        null => "",
        { Unit: StateUnit.Default } => " as a value without unit",
        _ => $" in the HomeBlaze unit {unit.Unit}"
    };

    /// <summary>Gets the <c>[State]</c> of a state attribute, which names the unit unless it is <see cref="StateUnit.Default"/>.</summary>
    public static string GetStateAttribute(StateInfo state, UnitConversion? unit)
    {
        var arguments = new List<string>();
        if (unit is { Unit: not StateUnit.Default })
        {
            arguments.Add($"Unit = StateUnit.{unit.Unit}");
        }

        if (state.IsDiscrete)
        {
            arguments.Add("IsDiscrete = true");
        }

        if (state.IsCumulative)
        {
            arguments.Add("IsCumulative = true");
        }

        if (!state.IsHistorized)
        {
            arguments.Add("IsHistorized = false");
        }

        return arguments.Count == 0 ? "[State]" : $"[State({string.Join(", ", arguments)})]";
    }

    /// <summary>Gets the <c>[OperationParameter]</c> that names the unit of a parameter, followed by a space, or nothing.</summary>
    public static string GetParameterAttribute(UnitConversion? unit)
        => unit is null || unit.Unit == StateUnit.Default ? "" : $"[OperationParameter(Unit = StateUnit.{unit.Unit})] ";

    /// <summary>
    /// Gets the call that converts a value in the HomeBlaze unit to its wire value of the C# type <paramref name="wireType"/>,
    /// throwing for a value outside the type's range or off its step.
    /// </summary>
    public static string GetToWire(UnitConversion unit, string wireType, string parameter)
        => $"MatterUnits.ToWire({parameter}, {unit.Divisor}, {wireType}.MinValue, {wireType}.MaxValue, nameof({parameter}))";

    /// <summary>
    /// Writes the signature and body of the setter of an attribute whose property is a decimal in a HomeBlaze unit; it
    /// takes the value in that unit. An unsigned wire type selects the unsigned <c>WriteAttributeAsync</c> overload.
    /// </summary>
    public static void WriteConvertedAttributeSetter(CodeWriter writer, AttributeDefinition attribute, string wireType, bool isUnsigned, UnitConversion unit)
    {
        var cast = isUnsigned ? "(ulong?)" : "";
        writer.Line("/// <exception cref=\"ArgumentOutOfRangeException\">The value is outside the range of the wire type.</exception>");
        writer.Line($"/// <exception cref=\"ArgumentException\">The value is not a multiple of {unit.Step}.</exception>");
        writer.Line($"public Task Set{attribute.Name}Async(decimal{(attribute.IsNullable ? "?" : "")} value, CancellationToken cancellationToken = default)");
        writer.Line($"    => WriteAttributeAsync({CodeWriter.Hex(attribute.Id)}, {cast}{GetToWire(unit, wireType, "value")}, cancellationToken);");
    }
}
