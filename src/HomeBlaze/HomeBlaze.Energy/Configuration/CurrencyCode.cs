namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// The code of a currency with the three letters of ISO 4217, such as <c>CHF</c>.
/// </summary>
public static class CurrencyCode
{
    /// <summary>
    /// Whether a text has the form of a code, in upper or lower case. It does not say whether there is such a currency.
    /// </summary>
    public static bool IsValid(string? code) => code is { Length: 3 } && code.All(char.IsAsciiLetter);
}
