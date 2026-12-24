using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// Checks whether a property can have the value that a path of the configuration stands for.
/// </summary>
internal static class PropertyCheck
{
    /// <summary>
    /// Finds out why a property is not the right one, as the end of a sentence that begins with its path. Null when it is.
    /// </summary>
    public static string? FindProblem(RegisteredSubjectProperty property, StateUnit unit)
    {
        if (!IsNumber(property.Type))
        {
            return "leads to no number";
        }

        // Without a unit nothing is known, for example at a property of a virtual subject.
        var actualUnit = property.GetStateMetadata()?.Unit ?? StateUnit.Default;
        return actualUnit == unit || actualUnit == StateUnit.Default ? null : $"has the unit {actualUnit} instead of {unit}";
    }

    private static bool IsNumber(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return !type.IsEnum && Type.GetTypeCode(type) is >= TypeCode.SByte and <= TypeCode.Decimal;
    }
}
