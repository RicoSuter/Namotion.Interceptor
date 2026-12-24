using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Prices.Periods;
using HomeBlaze.Energy.Blazor.Editing.Prices.Times;
using HomeBlaze.Energy.Blazor.Editing.Validation;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Simulation.Setup;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Prices.Periods;

/// <summary>The dialog has its own logic for days and times. It has to agree with the one that the energy manager calculates with.</summary>
public class RandomTariffTests
{
    private const int Tariffs = 400;

    // A leap year, and the days of a year without 29 February are the same.
    private const int Year = 2028;

    [Fact]
    public void WhenATariffIsShown_ThenItsDaysAndPricesAreThoseThatTheManagerCalculatesWith()
    {
        // Arrange
        var random = new Random(4711);
        var (accepted, rejected, comparisons) = (0, 0, 0);
        for (var run = 0; run < Tariffs; run++)
        {
            var draft = CreateTariff(random);

            // Act
            var isValid = TariffValidator.Validate(draft).Count == 0;
            var tariff = TryCreate(draft);

            // Assert
            Assert.Equal(tariff is not null, isValid);
            if (tariff is null)
            {
                rejected++;
            }
            else
            {
                accepted++;
                comparisons += Compare(draft, tariff);
            }
        }

        Assert.True(accepted > 100 && rejected > 100, $"{accepted} accepted, {rejected} rejected");
        Assert.True(comparisons > 100_000, $"{comparisons} comparisons");
    }

    private static int Compare(TariffDraft draft, Tariff tariff)
    {
        var comparisons = 0;
        var uncovered = YearDays.GetUncovered(draft.Periods);
        var lines = draft.Periods.Append<PricesDraft>(draft).ToDictionary(prices => prices, prices => DayPrices.Create(prices, prices.ImportPrice ?? draft.ImportPrice));
        for (var date = new DateOnly(Year, 1, 1); date.Year == Year; date = date.AddDays(1))
        {
            var period = draft.Periods.SingleOrDefault(period => YearDays.Contains(period, date.Month, date.Day));
            Assert.Equal(period is null, uncovered.Any(part => IsIn(part, date)));
            var days = date.DayOfWeek switch
            {
                DayOfWeek.Saturday => TariffDays.Saturday,
                DayOfWeek.Sunday => TariffDays.SundayAndHoliday,
                _ => TariffDays.Weekday
            };
            var start = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            foreach (var span in lines[(PricesDraft?)period ?? draft].Single(line => line.Days == days).Spans)
            {
                Assert.Equal(span.ImportPrice, tariff.GetPrice(start + span.From).Import);
                Assert.Equal(span.ImportPrice, tariff.GetPrice(start + span.To - TimeSpan.FromTicks(1)).Import);
                comparisons += 2;
            }
        }

        return comparisons;
    }

    // A part can reach over the new year.
    private static bool IsIn((DateOnly From, DateOnly To) part, DateOnly date)
    {
        var (from, to, day) = ((part.From.Month, part.From.Day), (part.To.Month, part.To.Day), (date.Month, date.Day));
        return from.CompareTo(to) <= 0
            ? day.CompareTo(from) >= 0 && day.CompareTo(to) <= 0
            : day.CompareTo(from) >= 0 || day.CompareTo(to) <= 0;
    }

    private static Tariff? TryCreate(TariffDraft draft)
    {
        try
        {
            return TariffFactory.Create(draft.ToConfiguration(), TimeZoneInfo.Utc).Tariff;
        }
        catch (EnergyConfigurationException)
        {
            return null;
        }
    }

    private static TariffDraft CreateTariff(Random random)
    {
        var tariff = new TariffDraft(new TariffConfiguration()) { ImportPrice = CreatePrice(random), ExportPrice = CreatePrice(random) };
        AddWindows(random, tariff);
        for (var count = random.Next(4); count > 0; count--)
        {
            // Days around the end of a month, of which some do not exist, are where the calendar is difficult.
            var period = new PeriodDraft
            {
                FromMonth = random.Next(1, 13), FromDay = CreateDay(random), ToMonth = random.Next(1, 13), ToDay = CreateDay(random), ImportPrice = random.Next(3) == 0 ? null : CreatePrice(random)
            };
            AddWindows(random, period);
            tariff.Periods.Add(period);
        }

        return tariff;
    }

    private static void AddWindows(Random random, PricesDraft prices)
    {
        for (var count = random.Next(3); count > 0; count--)
        {
            prices.Windows.Add(new WindowDraft(CreateTime(random), CreateTime(random), (TariffDays)random.Next(1, 8)) { ImportPrice = CreatePrice(random) });
        }
    }

    private static int CreateDay(Random random) => random.Next(3) == 0 ? random.Next(28, 32) : random.Next(1, 29);

    // All different, so that a wrong part of the year or a wrong time never has the right price by chance.
    private static decimal CreatePrice(Random random) => random.Next(1, 1_000_000) / 1_000_000m;

    private static TimeOnly CreateTime(Random random) => new(random.Next(24), 30 * random.Next(2));
}
