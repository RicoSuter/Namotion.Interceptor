using System.Globalization;

namespace HomeBlaze.Energy.Blazor.Editing.Fields.Numbers;

/// <summary>
/// Reads and writes numbers as an owner types them. A point and a comma both separate the decimals, whatever the language of the installation is,
/// because 0,30 must never become 30.
/// </summary>
internal static class NumberText
{
    // Removes the zeros at the end that a conversion adds, so that the file has 5000 and not 5000.00.
    private const decimal NormalizingDivisor = 1.0000000000000000000000000000m;

    // Far above every sensible value, but low enough to calculate with.
    private const decimal Limit = 1_000_000_000m;

    private const decimal LargestFactor = 1000m;

    /// <summary>Whether a value of the configuration is low enough to calculate with. A file can have one that could never be typed.</summary>
    public static bool IsCalculable(decimal value) => Math.Abs(value) <= Limit * LargestFactor;

    /// <summary>Reads a number without separators between thousands.</summary>
    public static bool TryParse(string text, out decimal number) =>
        decimal.TryParse(
            text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number)
        && Math.Abs(number) <= Limit;

    /// <summary>Shows a value of the configuration in the unit of the field, or as it is when it is too large to calculate with.</summary>
    /// <param name="value">The value of the configuration.</param>
    /// <param name="factor">How much of the configuration one unit of the field is, such as 1000 W for 1 kW.</param>
    public static string Format(decimal value, decimal factor) =>
        (IsCalculable(value) ? ToNumber(value, factor) : value).ToString(CultureInfo.CurrentCulture);

    /// <summary>Turns a value of the configuration into the number of the field.</summary>
    /// <inheritdoc cref="Format" path="/param[@name='factor']"/>
    public static decimal ToNumber(decimal value, decimal factor) => factor == 1m ? value : value / factor / NormalizingDivisor;

    /// <summary>Turns a number of the field into the value of the configuration.</summary>
    /// <inheritdoc cref="Format" path="/param[@name='factor']"/>
    public static decimal ToValue(decimal number, decimal factor) => factor == 1m ? number : number * factor / NormalizingDivisor;
}
