using System.Globalization;

namespace HomeBlaze.Energy.Tariffs;

/// <summary>
/// Turns a point in time into an import and an export price by the local time of a time zone.
/// The constructor validates and prepares, <see cref="GetPrice"/> does not allocate.
/// </summary>
internal sealed class Tariff
{
    // A leap year, so that 29 February has a day number and the ranges of the periods compare by calendar day.
    private const int ReferenceYear = 2000;

    private readonly TimeZoneInfo _timeZone;
    private readonly HashSet<DateOnly> _holidays;
    private readonly PreparedPeriod[] _periods;
    private readonly TariffDayPrices _pricesOutsidePeriods;

    /// <exception cref="ArgumentException">
    /// A period or window is invalid, or two periods, or two windows of the tariff or of a period on a shared day type, overlap. The message names them.
    /// </exception>
    public Tariff(TariffDefinition definition, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(timeZone);

        _timeZone = timeZone;
        _holidays = definition.Holidays.IsDefault ? [] : [.. definition.Holidays];
        _pricesOutsidePeriods = new TariffDayPrices(new EnergyPrice(definition.DefaultImportPrice, definition.DefaultExportPrice), definition.Windows, place: string.Empty);

        var periods = definition.Periods.IsDefault ? [] : definition.Periods;
        _periods = new PreparedPeriod[periods.Length];
        for (var index = 0; index < periods.Length; index++)
        {
            _periods[index] = PreparePeriod(periods[index], index, definition);
        }

        for (var first = 0; first < _periods.Length; first++)
        {
            for (var second = first + 1; second < _periods.Length; second++)
            {
                if (_periods[first].Overlaps(_periods[second]))
                {
                    throw new ArgumentException(
                        $"Periods overlap: {_periods[first].Description} and {_periods[second].Description}.", nameof(definition));
                }
            }
        }
    }

    /// <summary>
    /// The prices at a point in time, whatever its offset: the local time in the time zone of the tariff decides about period, day and window.
    /// </summary>
    public EnergyPrice GetPrice(DateTimeOffset time)
    {
        var local = TimeZoneInfo.ConvertTime(time, _timeZone);
        var date = DateOnly.FromDateTime(local.DateTime);
        var dayNumber = DayNumber(date.Month, date.Day);

        var prices = _pricesOutsidePeriods;
        foreach (var period in _periods)
        {
            if (period.Contains(dayNumber))
            {
                prices = period.Prices;
                break;
            }
        }

        return prices.GetPrice(GetDayType(date), local.TimeOfDay.Ticks);
    }

    private TariffDays GetDayType(DateOnly date)
    {
        if (_holidays.Contains(date))
        {
            return TariffDays.SundayAndHoliday;
        }

        return date.DayOfWeek switch
        {
            DayOfWeek.Saturday => TariffDays.Saturday,
            DayOfWeek.Sunday => TariffDays.SundayAndHoliday,
            _ => TariffDays.Weekday,
        };
    }

    private static PreparedPeriod PreparePeriod(TariffPeriod period, int index, TariffDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(period);

        var name = string.IsNullOrWhiteSpace(period.Name) ? string.Empty : $" '{period.Name}'";
        var description = $"period {index + 1}{name} ({FormatDay(period.FromMonth, period.FromDay)} to {FormatDay(period.ToMonth, period.ToDay)})";
        var from = ValidateDate(period.FromMonth, period.FromDay, description);
        var to = ValidateDate(period.ToMonth, period.ToDay, description);
        var defaultPrice = new EnergyPrice(period.DefaultImportPrice ?? definition.DefaultImportPrice, period.DefaultExportPrice ?? definition.DefaultExportPrice);
        return new PreparedPeriod(description, from, to, new TariffDayPrices(defaultPrice, period.Windows, $" in {description}"));
    }

    private static int ValidateDate(int month, int day, string description)
    {
        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(ReferenceYear, month))
        {
            throw new ArgumentException($"The first or last day does not exist in {description}.");
        }

        return DayNumber(month, day);
    }

    private static string FormatDay(int month, int day) =>
        month is >= 1 and <= 12 ? $"{day} {CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(month)}" : $"{day} of month {month}";

    private static int DayNumber(int month, int day) =>
        new DateOnly(ReferenceYear, month, day).DayOfYear;

    // Two circular ranges intersect when one of them starts inside the other.
    private sealed class PreparedPeriod(string description, int from, int to, TariffDayPrices prices)
    {
        private readonly int _from = from;
        private readonly int _to = to;

        public string Description { get; } = description;

        public TariffDayPrices Prices { get; } = prices;

        public bool Contains(int dayNumber) =>
            _from <= _to ? dayNumber >= _from && dayNumber <= _to : dayNumber >= _from || dayNumber <= _to;

        public bool Overlaps(PreparedPeriod other) =>
            Contains(other._from) || other.Contains(_from);
    }
}
