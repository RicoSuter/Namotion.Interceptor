using System.Collections.Immutable;
using System.Globalization;
using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Prices;
using HomeBlaze.Energy.Blazor.Editing.Prices.Times;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Prices.Times;

public class DayPricesTests
{
    [Fact]
    public void WhenATimeHasItsOwnPrice_ThenTheRestOfTheDayHasTheNormalOne()
    {
        // Arrange
        var period = CreatePeriod(("22:00", "06:00", WindowDraft.AllDays, 0.2m));

        // Act
        var days = DayPrices.Create(period, 0.28m);

        // Assert
        Assert.Equal(3, days.Count);
        Assert.All(days, day => Assert.Equal("00:00-06:00 0.2, 06:00-22:00 0.28 normal, 22:00-24:00 0.2", Describe(day)));
    }

    [Fact]
    public void WhenTimesOverlap_ThenTheCommonPartShowsIt()
    {
        // Arrange
        var period = CreatePeriod(("07:00", "20:00", TariffDays.Weekday, 0.3m), ("19:30", "22:00", WindowDraft.AllDays, 0.2m));

        // Act
        var days = DayPrices.Create(period, 0.28m);

        // Assert
        Assert.Equal("00:00-07:00 0.28 normal, 07:00-19:30 0.3, 19:30-20:00 ? overlaps, 20:00-22:00 0.2, 22:00-24:00 0.28 normal", Describe(days[0]));
        Assert.Equal("00:00-19:30 0.28 normal, 19:30-22:00 0.2, 22:00-24:00 0.28 normal", Describe(days[1]));
    }

    [Fact]
    public void WhenThePricesOfRandomPeriodsAreShown_ThenTheyAreThoseThatTheManagerCalculatesWith()
    {
        // Arrange
        var random = new Random(4711);
        var comparisons = 0;
        for (var run = 0; run < 200; run++)
        {
            var period = new PeriodDraft();
            for (var count = random.Next(4); count > 0; count--)
            {
                period.Windows.Add(new WindowDraft(CreateTime(), CreateTime(), (TariffDays)random.Next(1, 8)) { ImportPrice = random.Next(1, 9) });
            }

            if (period.Windows.Exists(window => window.From == window.To && window.From != TimeOnly.MinValue)
                || period.Windows.SelectMany((first, index) => period.Windows.Skip(index + 1).Select(second => (first, second))).Any(pair => DayPrices.Overlap(pair.first, pair.second)))
            {
                Assert.Throws<ArgumentException>(() => CreateTariff(period));
                continue;
            }

            // Act
            var days = DayPrices.Create(period, 0.5m);

            // Assert
            var tariff = CreateTariff(period);
            foreach (var (day, date) in days.Zip([new DateOnly(2026, 6, 5), new DateOnly(2026, 6, 6), new DateOnly(2026, 6, 7)]))
            {
                foreach (var span in day.Spans)
                {
                    var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                    Assert.Equal(span.ImportPrice, tariff.GetPrice(start + span.From).Import);
                    Assert.Equal(span.ImportPrice, tariff.GetPrice(start + span.To - TimeSpan.FromTicks(1)).Import);
                    comparisons++;
                }
            }
        }

        Assert.True(comparisons > 500);

        TimeOnly CreateTime() => new(random.Next(24), 30 * random.Next(2));
    }

    [Fact]
    public void WhenTheRestOfTheDayIsFilled_ThenNoTimeWithoutAPriceIsLeftAndNothingOverlaps()
    {
        // Arrange
        var period = CreatePeriod(("07:00", "20:00", TariffDays.Weekday, 0.3m), ("07:00", "12:00", TariffDays.Saturday, 0.3m));

        // Act
        var windows = DayPrices.CreateWindowsForGaps(period, 0.28m);

        // Assert: one that reaches over midnight is a single one.
        Assert.Equal(
            ["20:00 to 07:00 Weekday", "12:00 to 07:00 Saturday", "00:00 to 00:00 SundayAndHoliday"],
            windows.Select(window => $"{PriceText.GetTime(window)} {window.Days}"));
        Assert.All(windows, window => Assert.Equal(0.28m, window.ImportPrice));
        period.Windows.AddRange(windows);
        Assert.All(DayPrices.Create(period, null), day => Assert.All(day.Spans, span => Assert.Single(span.Windows)));
    }

    private static PeriodDraft CreatePeriod(params (string From, string To, TariffDays Days, decimal Price)[] windows)
    {
        var period = new PeriodDraft();
        period.Windows.AddRange(windows.Select(window =>
            new WindowDraft(TimeOnly.Parse(window.From, CultureInfo.InvariantCulture), TimeOnly.Parse(window.To, CultureInfo.InvariantCulture), window.Days) { ImportPrice = window.Price }));
        return period;
    }

    private static Tariff CreateTariff(PeriodDraft period) => new(
        new TariffDefinition(
            0.5m,
            0.1m,
            [.. period.Windows.Select(window => new TariffWindow(window.Days, window.From, window.To, window.ImportPrice!.Value, null))],
            ImmutableArray<TariffPeriod>.Empty,
            ImmutableArray<DateOnly>.Empty),
        TimeZoneInfo.Utc);

    private static string Describe(DayPrices day) => string.Join(", ", day.Spans.Select(span =>
    {
        var note = span.Windows.Count switch { 0 => " normal", 1 => string.Empty, _ => " overlaps" };
        return $"{Format(span.From)}-{Format(span.To)} {span.ImportPrice?.ToString(CultureInfo.InvariantCulture) ?? "?"}{note}";
    }));

    private static string Format(TimeSpan time) => $"{(int)time.TotalHours:00}:{time.Minutes:00}";
}
