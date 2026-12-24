namespace HomeBlaze.Energy.Blazor.Editing.Fields.Numbers;

/// <summary>Finds numbers that are allowed but hardly meant, usually because they are in another unit.</summary>
internal static class NumberHint
{
    private const decimal LargestUsualPower = 100m;
    private const decimal LargestUsualCapacity = 500m;
    private const decimal LargestUsualPrice = 2m;

    // In others such as JPY or SEK, more than 2 is a normal price.
    private static readonly string[] CurrenciesWithCents = ["EUR", "CHF", "USD", "CAD", "AUD", "NZD", "GBP"];

    /// <param name="unit">The unit of the field, or null.</param>
    /// <param name="number">The number in this unit.</param>
    /// <returns>A sentence for next to the field, or null.</returns>
    public static string? Get(string? unit, decimal number) => unit switch
    {
        "kW" when number > LargestUsualPower => Describe(unit, number, "very much", "in watts", factor: 1000m),
        "kWh" when number > LargestUsualCapacity => Describe(unit, number, "very much", "in watt hours", factor: 1000m),
        "%" when number is > 0m and < 1m => Describe(unit, number, "very little", "a share of 1", factor: 0.01m),
        _ => null
    };

    /// <summary>Finds a price that is probably in cents.</summary>
    /// <param name="currency">A currency of <see cref="Texts.CurrencyText"/>, or null when it is not known.</param>
    /// <param name="unit">The unit of the field.</param>
    /// <param name="price">The price of one kWh.</param>
    /// <returns>A sentence for next to the field, or null.</returns>
    public static string? GetForPrice(string? currency, string unit, decimal price)
    {
        var isUsual = Math.Abs(price) <= LargestUsualPrice || (currency is not null && !CurrenciesWithCents.Contains(currency));
        var otherUnit = currency == "GBP" ? "in pence" : "in cents";
        return isUsual ? null : Describe(unit, price, "very much", otherUnit, factor: 100m);
    }

    private static string Describe(string unit, decimal number, string amount, string otherUnit, decimal factor) =>
        $"{NumberText.Format(number, factor: 1m)} {unit} is {amount}. If it is {otherUnit}, enter {NumberText.Format(number, factor)}.";
}
