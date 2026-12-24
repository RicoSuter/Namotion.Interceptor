using System.Globalization;

namespace HomeBlaze.Energy.Blazor.Texts;

/// <summary>Formats the numbers of the energy manager for an owner: kW, kWh, money and durations with a sensible precision.</summary>
internal static class EnergyFormat
{
    /// <summary>The energy in Wh below which <see cref="Energy"/> shows 0 kWh.</summary>
    public const decimal SmallestEnergy = 50m;

    /// <summary>The power in W below which a car does not charge and the sun does not shine: it is the standby of a device or the rounding of a full car.</summary>
    public const decimal SmallestPower = 100m;

    /// <summary>A power in W, shown in kW from 1 kW.</summary>
    public static string Power(decimal power)
    {
        var rounded = Round(power, 0);
        return Math.Abs(rounded) < 1000m ? $"{rounded:0} W" : $"{Round(power / 1000m, 1):0.#} kW";
    }

    /// <summary>A power in W that changed between two values, shown as one when both look the same.</summary>
    public static string PowerRange(decimal minimum, decimal maximum)
    {
        var (first, last) = (Power(minimum), Power(maximum));
        if (first == last)
        {
            return last;
        }

        var (number, unit) = (first.Split(' ')[0], first.Split(' ')[1]);
        return last.EndsWith($" {unit}", StringComparison.Ordinal) ? $"{number} to {last}" : $"{first} to {last}";
    }

    /// <summary>An energy in Wh, shown in kWh without decimals from 100 kWh.</summary>
    public static string Energy(decimal energy)
    {
        var kilowattHours = Round(energy / 1000m, 1);
        return Math.Abs(kilowattHours) < 100m ? $"{kilowattHours:0.#} kWh" : $"{Round(kilowattHours, 0):N0} kWh";
    }

    /// <summary>An amount with the sign of its currency, in the number format of the installation.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="currency">A currency of <see cref="CurrencyText"/>, or null for an amount without a sign.</param>
    public static string Money(decimal amount, string? currency)
    {
        if (currency is null)
        {
            return $"{RoundMoney(amount, currency):N2}";
        }

        var format = CultureInfo.CurrentCulture.NumberFormat;
        if (currency != CurrencyText.Detected)
        {
            format = (NumberFormatInfo)format.Clone();
            format.CurrencySymbol = currency;
            format.CurrencyDecimalDigits = CurrencyText.GetDecimals(currency);

            // Letters need a space, which many languages do not have next to a sign.
            var isInFront = format.CurrencyPositivePattern is 0 or 2;
            (format.CurrencyPositivePattern, format.CurrencyNegativePattern) = isInFront ? (2, 9) : (3, 8);
        }

        return Round(amount, format.CurrencyDecimalDigits).ToString("C", format);
    }

    /// <summary>
    /// Rounds an amount to what <see cref="Money"/> shows. A difference or a sum of shown amounts is calculated with these, so that it is right for
    /// whoever checks it.
    /// </summary>
    public static decimal RoundMoney(decimal amount, string? currency)
    {
        if (currency is null)
        {
            return Round(amount, CurrencyText.UsualDecimals);
        }

        return Round(amount, currency == CurrencyText.Detected ? CultureInfo.CurrentCulture.NumberFormat.CurrencyDecimalDigits : CurrencyText.GetDecimals(currency));
    }

    /// <summary>A share from 0 to 1 in whole percent.</summary>
    public static string Percent(decimal share) => $"{Round(share * 100m, 0):0}%";

    /// <summary>A duration in minutes, from 2 h on in hours and from 1 day on in whole days.</summary>
    public static string Duration(TimeSpan duration)
    {
        if (duration >= TimeSpan.FromDays(1))
        {
            return Count((int)duration.TotalDays, "day");
        }

        if (duration < TimeSpan.FromMinutes(1))
        {
            return "less than 1 min";
        }

        if (duration < TimeSpan.FromHours(1))
        {
            return $"{duration.Minutes} min";
        }

        return duration.Minutes == 0 ? $"{duration.Hours} h" : $"{duration.Hours} h {duration.Minutes} min";
    }

    /// <summary>A number of days with their parts, shown in hours below 1 day and in whole days from a week on.</summary>
    public static string Days(decimal days)
    {
        if (days < 1m)
        {
            var hours = days * 24m;
            return hours < 1m ? "less than 1 hour" : Count((int)Round(hours, 0), "hour");
        }

        var rounded = Round(days, days < 7m ? 1 : 0);
        return rounded == 1m ? "1 day" : $"{rounded:0.#} days";
    }

    /// <summary>A number with its noun, such as "1 car" or "2 cars".</summary>
    public static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    // Adding 0 removes the sign of a negative value that is rounded to 0.
    private static decimal Round(decimal value, int decimals) => decimal.Round(value, decimals, MidpointRounding.AwayFromZero) + 0m;
}
