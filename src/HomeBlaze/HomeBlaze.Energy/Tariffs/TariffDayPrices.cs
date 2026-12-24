using System.Collections.Immutable;
using System.Globalization;

namespace HomeBlaze.Energy.Tariffs;

/// <summary>
/// The prices within a day, the same for all days of one part of the year. The constructor validates and prepares,
/// <see cref="GetPrice"/> does not allocate.
/// </summary>
internal sealed class TariffDayPrices
{
    private readonly EnergyPrice _defaultPrice;
    private readonly PreparedWindow[] _windows;

    /// <param name="defaultPrice">Applies where no window matches. Its export price also applies to windows without one.</param>
    /// <param name="windows">The windows. A default array counts as empty.</param>
    /// <param name="place">Follows the names of the windows in error messages, such as " in period 1", or empty.</param>
    /// <exception cref="ArgumentException">A window is invalid, or two of them on a shared day type overlap. The message names them.</exception>
    public TariffDayPrices(EnergyPrice defaultPrice, ImmutableArray<TariffWindow> windows, string place)
    {
        _defaultPrice = defaultPrice;
        windows = windows.IsDefault ? [] : windows;
        _windows = new PreparedWindow[windows.Length];
        for (var index = 0; index < windows.Length; index++)
        {
            _windows[index] = PrepareWindow(windows[index], index, place, defaultPrice.Export);
        }

        for (var first = 0; first < _windows.Length; first++)
        {
            for (var second = first + 1; second < _windows.Length; second++)
            {
                if (_windows[first].Overlaps(_windows[second]))
                {
                    throw new ArgumentException($"Windows overlap{place}: {_windows[first].Description} and {_windows[second].Description}.");
                }
            }
        }
    }

    /// <summary>
    /// The prices at a time of a day.
    /// </summary>
    /// <param name="days">The single day type of the day.</param>
    /// <param name="timeOfDay">The local time in ticks since midnight.</param>
    public EnergyPrice GetPrice(TariffDays days, long timeOfDay)
    {
        foreach (var window in _windows)
        {
            if ((window.Days & days) != 0 && window.Contains(timeOfDay))
            {
                return window.Price;
            }
        }

        return _defaultPrice;
    }

    private static PreparedWindow PrepareWindow(TariffWindow window, int index, string place, decimal defaultExportPrice)
    {
        ArgumentNullException.ThrowIfNull(window);

        var description = $"window {index + 1} ({window.Days} {window.From.ToString("HH:mm", CultureInfo.InvariantCulture)} to {window.To.ToString("HH:mm", CultureInfo.InvariantCulture)})";
        const TariffDays all = TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday;
        if (window.Days == 0 || (window.Days & ~all) != 0)
        {
            throw new ArgumentException($"No known day type is set for {description}{place}.");
        }

        var from = window.From.Ticks;
        var to = window.To.Ticks;
        if (from == to && from != 0)
        {
            throw new ArgumentException($"Start and end are the same time in {description}{place}. Use 00:00 to 00:00 for the whole day.");
        }

        var price = new EnergyPrice(window.ImportPrice, window.ExportPrice ?? defaultExportPrice);
        return new PreparedWindow(description, window.Days, from, to, price);
    }

    private readonly struct PreparedWindow(string description, TariffDays days, long from, long to, EnergyPrice price)
    {
        private readonly long _from = from;
        private readonly long _to = to;

        public string Description { get; } = description;

        public TariffDays Days { get; } = days;

        public EnergyPrice Price { get; } = price;

        public bool Contains(long ticks)
        {
            if (_from == _to)
            {
                return true;
            }

            // To at 00:00 is the end of the day, which the wrapping branch expresses as ticks >= from.
            return _from < _to ? ticks >= _from && ticks < _to : ticks >= _from || ticks < _to;
        }

        public bool Overlaps(PreparedWindow other) =>
            (Days & other.Days) != 0 && (Contains(other._from) || other.Contains(_from));
    }
}
