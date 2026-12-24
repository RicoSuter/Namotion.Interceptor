using System.Collections.Frozen;
using System.Globalization;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>The currency of an energy manager and its sign. A currency is an ISO code in upper case, or null when it is not known.</summary>
internal static class CurrencyText
{
    /// <summary>The decimals of most currencies, also of an unknown one.</summary>
    public const int UsualDecimals = 2;

    private static readonly Lazy<FrozenDictionary<string, int>> Decimals = new(ReadDecimals);

    /// <summary>The currency of the language of the computer, or null when it has none, such as in many containers.</summary>
    public static string? Detected => GetCurrency(CultureInfo.CurrentCulture);

    /// <summary>Gets the currency of an energy manager.</summary>
    public static string? Get(EnergyManager manager) => Get(manager.Tariff.Currency);

    /// <summary>Gets the currency for a setting: the one of the computer for an empty setting, and none for an invalid one.</summary>
    public static string? Get(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
        {
            return Detected;
        }

        return CurrencyCode.IsValid(setting) ? setting.ToUpperInvariant() : null;
    }

    /// <summary>Gets what stands next to an amount: the sign that the language of the computer has for its own currency, and the code of any other one.</summary>
    public static string? GetSign(string? currency) =>
        currency is not null && currency == Detected ? CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol : currency;

    /// <summary>Gets how many decimals an amount usually has, such as 0 for JPY, or 2 for a currency that no language of the computer uses.</summary>
    public static int GetDecimals(string currency) => Decimals.Value.GetValueOrDefault(currency, UsualDecimals);

    // There is no list of currencies, only the languages with theirs.
    private static FrozenDictionary<string, int> ReadDecimals() => CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(culture => (Currency: GetCurrency(culture), culture.NumberFormat.CurrencyDecimalDigits))
        .Where(entry => entry.Currency is not null)
        .DistinctBy(entry => entry.Currency)
        .ToFrozenDictionary(entry => entry.Currency!, entry => entry.CurrencyDecimalDigits);

    private static string? GetCurrency(CultureInfo culture)
    {
        // A language without a country, such as "de", does not say which currency it is.
        if (culture.IsNeutralCulture || culture.Name.Length == 0)
        {
            return null;
        }

        try
        {
            return new RegionInfo(culture.Name).ISOCurrencySymbol is var code && CurrencyCode.IsValid(code) ? code : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
