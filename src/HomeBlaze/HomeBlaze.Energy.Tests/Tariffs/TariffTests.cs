using System.Collections.Immutable;
using System.Globalization;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Tests.Tariffs;

public class TariffTests
{
    private static readonly TimeZoneInfo Zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");

    private const TariffDays EveryDay = TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday;

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute)
    {
        var local = new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Zurich.GetUtcOffset(local));
    }

    private static TariffWindow Window(TariffDays days, int fromHour, int toHour, decimal import, decimal? export = null) =>
        new(days, new TimeOnly(fromHour, 0), new TimeOnly(toHour, 0), import, export);

    private static TariffPeriod Period(string name, int fromMonth, int fromDay, int toMonth, int toDay, params TariffWindow[] windows) =>
        new(name, fromMonth, fromDay, toMonth, toDay, [.. windows]);

    private static Tariff Create(decimal defaultImport, decimal defaultExport, ImmutableArray<TariffPeriod> periods, ImmutableArray<DateOnly> holidays = default) =>
        new(new TariffDefinition(defaultImport, defaultExport, Windows: default, periods, holidays), Zurich);

    private static Tariff FourLevels()
    {
        var winter = Period("Winter", 10, 1, 3, 31,
            Window(TariffDays.Weekday, 6, 22, 0.30m, 0.08m),
            Window(TariffDays.Weekday, 22, 6, 0.20m, 0.05m),
            Window(TariffDays.Saturday | TariffDays.SundayAndHoliday, 0, 0, 0.18m, 0.04m));
        var summer = Period("Summer", 4, 1, 9, 30,
            Window(TariffDays.Weekday, 6, 22, 0.25m, 0.07m),
            Window(TariffDays.Weekday, 22, 6, 0.15m, 0.03m),
            Window(TariffDays.Saturday | TariffDays.SundayAndHoliday, 0, 0, 0.12m, 0.02m));
        return Create(1m, 0.5m, [winter, summer]);
    }

    [Theory]
    [InlineData(2026, 1, 14, 12, 0, 0.30, 0.08)]
    [InlineData(2026, 1, 14, 23, 0, 0.20, 0.05)]
    [InlineData(2026, 1, 17, 12, 0, 0.18, 0.04)]
    [InlineData(2026, 1, 18, 12, 0, 0.18, 0.04)]
    [InlineData(2026, 7, 15, 12, 0, 0.25, 0.07)]
    [InlineData(2026, 7, 15, 3, 0, 0.15, 0.03)]
    [InlineData(2026, 7, 19, 12, 0, 0.12, 0.02)]
    public void WhenPeriodDayAndTimeMatch_ThenTheWindowPriceApplies(int year, int month, int day, int hour, int minute, double import, double export)
    {
        // Arrange
        var tariff = FourLevels();

        // Act
        var price = tariff.GetPrice(Local(year, month, day, hour, minute));

        // Assert
        Assert.Equal(new EnergyPrice((decimal)import, (decimal)export), price);
    }

    [Theory]
    [InlineData(2026, 12, 31, 12, 0, 0.30)]
    [InlineData(2027, 1, 1, 12, 0, 0.30)]
    [InlineData(2027, 3, 31, 23, 59, 0.20)]
    [InlineData(2027, 4, 1, 0, 0, 0.15)]
    public void WhenPeriodSpansTheNewYear_ThenItsFirstAndLastDayAreIncluded(int year, int month, int day, int hour, int minute, double import)
    {
        // Arrange
        var tariff = FourLevels();

        // Act
        var price = tariff.GetPrice(Local(year, month, day, hour, minute));

        // Assert
        Assert.Equal((decimal)import, price.Import);
    }

    [Theory]
    [InlineData(23, 0, 0.20)]
    [InlineData(5, 59, 0.20)]
    [InlineData(6, 0, 0.30)]
    [InlineData(21, 59, 0.30)]
    [InlineData(22, 0, 0.20)]
    public void WhenWindowCrossesMidnight_ThenToIsExclusive(int hour, int minute, double import)
    {
        // Arrange
        var tariff = FourLevels();

        // Act
        var price = tariff.GetPrice(Local(2026, 1, 14, hour, minute));

        // Assert
        Assert.Equal((decimal)import, price.Import);
    }

    [Fact]
    public void WhenWindowCrossesMidnight_ThenTheMorningBelongsToTheSameCalendarDay()
    {
        // Arrange
        var tariff = FourLevels();

        // Act
        var fridayMorning = tariff.GetPrice(Local(2026, 1, 16, 3, 0));
        var saturdayMorning = tariff.GetPrice(Local(2026, 1, 17, 3, 0));

        // Assert
        Assert.Equal(0.20m, fridayMorning.Import);
        Assert.Equal(0.18m, saturdayMorning.Import);
    }

    [Fact]
    public void WhenWindowEndsAtMidnight_ThenItCoversTheEndOfTheDay()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("All", 1, 1, 12, 31, Window(TariffDays.Weekday, 8, 0, 0.4m))]);

        // Act
        var price = tariff.GetPrice(Local(2026, 1, 14, 23, 59));

        // Assert
        Assert.Equal(0.4m, price.Import);
    }

    [Fact]
    public void WhenHolidayIsOnAWeekday_ThenTheSundayPriceApplies()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("All", 1, 1, 12, 31,
            Window(TariffDays.Weekday, 0, 0, 0.30m),
            Window(TariffDays.SundayAndHoliday, 0, 0, 0.10m))],
            [new DateOnly(2026, 1, 14)]);

        // Act
        var price = tariff.GetPrice(Local(2026, 1, 14, 12, 0));

        // Assert
        Assert.Equal(0.10m, price.Import);
    }

    [Fact]
    public void WhenHolidayIsASaturday_ThenTheSundayPriceApplies()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("All", 1, 1, 12, 31,
            Window(TariffDays.Saturday, 0, 0, 0.20m),
            Window(TariffDays.SundayAndHoliday, 0, 0, 0.10m))],
            [new DateOnly(2026, 1, 17)]);

        // Act
        var price = tariff.GetPrice(Local(2026, 1, 17, 12, 0));

        // Assert
        Assert.Equal(0.10m, price.Import);
    }

    [Fact]
    public void WhenHolidayIsASunday_ThenItStaysSundayPrice()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("All", 1, 1, 12, 31, Window(TariffDays.SundayAndHoliday, 0, 0, 0.10m))],
            [new DateOnly(2026, 1, 18)]);

        // Act
        var price = tariff.GetPrice(Local(2026, 1, 18, 12, 0));

        // Assert
        Assert.Equal(0.10m, price.Import);
    }

    [Fact]
    public void WhenNoWindowOrPeriodMatches_ThenTheDefaultPriceApplies()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("Winter", 10, 1, 3, 31, Window(TariffDays.Weekday, 8, 12, 0.3m))]);

        // Act
        var gapInDay = tariff.GetPrice(Local(2026, 1, 14, 13, 0));
        var gapInYear = tariff.GetPrice(Local(2026, 7, 14, 9, 0));

        // Assert
        Assert.Equal(new EnergyPrice(1m, 0.5m), gapInDay);
        Assert.Equal(new EnergyPrice(1m, 0.5m), gapInYear);
    }

    [Fact]
    public void WhenWindowHasNoExportPrice_ThenTheDefaultExportPriceApplies()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("All", 1, 1, 12, 31, Window(TariffDays.Weekday, 0, 0, 0.3m))]);

        // Act
        var price = tariff.GetPrice(Local(2026, 1, 14, 12, 0));

        // Assert
        Assert.Equal(new EnergyPrice(0.3m, 0.5m), price);
    }

    [Fact]
    public void WhenPeriodEndsOn28February_ThenTheLeapDayIsAGapInLeapYears()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("Winter", 10, 1, 2, 28, Window(TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday, 0, 0, 0.3m))]);

        // Act
        var lastDay = tariff.GetPrice(Local(2028, 2, 28, 12, 0));
        var leapDay = tariff.GetPrice(Local(2028, 2, 29, 12, 0));

        // Assert
        Assert.Equal(0.3m, lastDay.Import);
        Assert.Equal(1m, leapDay.Import);
    }

    [Theory]
    [InlineData(2027, 2, 28)]
    [InlineData(2028, 2, 28)]
    [InlineData(2028, 2, 29)]
    public void WhenPeriodEndsOn29February_ThenTheEndOfFebruaryIsCoveredInEveryYear(int year, int month, int day)
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("Winter", 10, 1, 2, 29, Window(TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday, 0, 0, 0.3m))]);

        // Act
        var price = tariff.GetPrice(Local(year, month, day, 12, 0));

        // Assert
        Assert.Equal(0.3m, price.Import);
    }

    [Fact]
    public void WhenPeriodEndsOn29February_ThenMarchFirstIsNotCovered()
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("Winter", 10, 1, 2, 29, Window(TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday, 0, 0, 0.3m))]);

        // Act
        var price = tariff.GetPrice(Local(2027, 3, 1, 12, 0));

        // Assert
        Assert.Equal(1m, price.Import);
    }

    [Theory]
    [InlineData("2026-01-14T06:00", 0.20, 0.30)]
    [InlineData("2026-01-14T22:00", 0.30, 0.20)]
    [InlineData("2026-01-17T00:00", 0.20, 0.18)]
    [InlineData("2026-04-01T00:00", 0.20, 0.15)]
    public void WhenAWindowDayOrPeriodBegins_ThenItsPriceAppliesFromTheFirstTick(string boundary, double before, double from)
    {
        // Arrange
        var tariff = FourLevels();
        var local = DateTime.Parse(boundary, CultureInfo.InvariantCulture);
        var time = new DateTimeOffset(local, Zurich.GetUtcOffset(local));

        // Act
        var lastTickBefore = tariff.GetPrice(time.AddTicks(-1));
        var firstTick = tariff.GetPrice(time);

        // Assert
        Assert.Equal((decimal)before, lastTickBefore.Import);
        Assert.Equal((decimal)from, firstTick.Import);
    }

    /// <summary>
    /// The window from 02:00 to 03:00 is the hour that does not exist on Sunday 28 March 2027, and that happens twice on Sunday 25 October 2026.
    /// So a conversion with the wrong offset gives another price on one side of the change.
    /// </summary>
    [Theory]
    [InlineData("2027-03-28T00:59:59.9999999Z", "2027-03-28T01:59:59.9999999+01:00", 0.1)]
    [InlineData("2027-03-28T01:00:00Z", "2027-03-28T03:00:00+02:00", 0.2)]
    [InlineData("2026-10-24T23:59:59.9999999Z", "2026-10-25T01:59:59.9999999+02:00", 0.1)]
    [InlineData("2026-10-25T00:00:00Z", "2026-10-25T02:00:00+02:00", 0.3)]
    [InlineData("2026-10-25T00:59:59.9999999Z", "2026-10-25T02:59:59.9999999+02:00", 0.3)]
    [InlineData("2026-10-25T01:00:00Z", "2026-10-25T02:00:00+01:00", 0.3)]
    [InlineData("2026-10-25T01:59:59.9999999Z", "2026-10-25T02:59:59.9999999+01:00", 0.3)]
    [InlineData("2026-10-25T02:00:00Z", "2026-10-25T03:00:00+01:00", 0.2)]
    public void WhenTheClocksChange_ThenPricesFollowTheLocalTime(string utc, string local, double expected)
    {
        // Arrange
        var tariff = Create(1m, 0.5m, [Period("All", 1, 1, 12, 31,
            Window(TariffDays.SundayAndHoliday, 22, 2, 0.1m),
            Window(TariffDays.SundayAndHoliday, 2, 3, 0.3m),
            Window(TariffDays.SundayAndHoliday, 3, 22, 0.2m))]);
        var utcTime = DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture);
        var localTime = DateTimeOffset.Parse(local, CultureInfo.InvariantCulture);

        // Act
        var priceOfUtcTime = tariff.GetPrice(utcTime);
        var priceOfLocalTime = tariff.GetPrice(localTime);

        // Assert
        Assert.Equal(utcTime, localTime);
        Assert.Equal((decimal)expected, priceOfUtcTime.Import);
        Assert.Equal((decimal)expected, priceOfLocalTime.Import);
    }

    [Fact]
    public void WhenThereAreNoPeriods_ThenTheWindowsOfTheTariffApplyAllYear()
    {
        // Arrange
        var tariff = new Tariff(new TariffDefinition(0.3m, 0.1m, [Window(EveryDay, 22, 6, 0.2m, 0.05m)], Periods: [], Holidays: []), Zurich);

        // Act
        var prices = new[] { Local(2026, 1, 14, 23, 0), Local(2026, 7, 14, 23, 0), Local(2026, 7, 14, 12, 0) }.Select(tariff.GetPrice);

        // Assert
        Assert.Equal([new EnergyPrice(0.2m, 0.05m), new EnergyPrice(0.2m, 0.05m), new EnergyPrice(0.3m, 0.1m)], prices);
    }

    [Fact]
    public void WhenADayIsInAPeriod_ThenNoWindowOfTheTariffAppliesToIt()
    {
        // Arrange
        var definition = new TariffDefinition(0.3m, 0.1m, [Window(EveryDay, 22, 6, 0.2m)], [Period("Winter", 10, 1, 3, 31, Window(EveryDay, 6, 12, 0.5m))], Holidays: []);
        var tariff = new Tariff(definition, Zurich);

        // Act
        var (winterNight, winterMorning, summerNight) =
            (tariff.GetPrice(Local(2026, 1, 14, 23, 0)), tariff.GetPrice(Local(2026, 1, 14, 8, 0)), tariff.GetPrice(Local(2026, 7, 14, 23, 0)));

        // Assert
        Assert.Equal((0.3m, 0.5m, 0.2m), (winterNight.Import, winterMorning.Import, summerNight.Import));
    }

    [Theory]
    [InlineData(null, null, 0.3, 0.1)]
    [InlineData(0.4, null, 0.4, 0.1)]
    [InlineData(null, -0.02, 0.3, -0.02)]
    [InlineData(0.4, 0.15, 0.4, 0.15)]
    public void WhenAPeriodHasItsOwnDefaultPrices_ThenTheyApplyOutsideOfItsWindowsAndToExportWithoutAPrice(
        double? import, double? export, double expectedImport, double expectedExport)
    {
        // Arrange
        var winter = Period("Winter", 10, 1, 3, 31, Window(EveryDay, 22, 6, 0.2m)) with { DefaultImportPrice = (decimal?)import, DefaultExportPrice = (decimal?)export };
        var tariff = new Tariff(new TariffDefinition(0.3m, 0.1m, Windows: [], [winter], Holidays: []), Zurich);

        // Act
        var (day, night, summer) = (tariff.GetPrice(Local(2026, 1, 14, 12, 0)), tariff.GetPrice(Local(2026, 1, 14, 23, 0)), tariff.GetPrice(Local(2026, 7, 14, 12, 0)));

        // Assert
        Assert.Equal(new EnergyPrice((decimal)expectedImport, (decimal)expectedExport), day);
        Assert.Equal(new EnergyPrice(0.2m, (decimal)expectedExport), night);
        Assert.Equal(new EnergyPrice(0.3m, 0.1m), summer);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void WhenOneOfFourPeriodsIsTheRestOfTheYear_ThenAllPricesAreTheSame(int rest)
    {
        // Arrange: each of them has its own prices in the night and at noon, and the winter lies over the new year.
        TariffPeriod[] periods =
        [
            .. new[] { Period("Winter", 12, 1, 2, 29), Period("Spring", 3, 1, 5, 31), Period("Summer", 6, 1, 8, 31), Period("Autumn", 9, 1, 11, 30) }
                .Select((period, index) => period with
                {
                    Windows = [Window(EveryDay, 22, 6, 0.1m + index), Window(TariffDays.Weekday, 11, 14, 0.2m + index, 0.01m * index)],
                    DefaultImportPrice = 0.3m + index,
                    DefaultExportPrice = 0.05m * index
                })
        ];
        var removed = periods[rest];
        var four = new Tariff(new TariffDefinition(9m, 9m, Windows: [], [.. periods], Holidays: []), Zurich);
        var threeAndRest = new Tariff(
            new TariffDefinition(removed.DefaultImportPrice!.Value, removed.DefaultExportPrice!.Value, removed.Windows, [.. periods.Where(period => period != removed)], Holidays: []),
            Zurich);

        // Act & Assert: a leap year and the one before it.
        for (var time = Local(2027, 1, 1, 0, 0); time < Local(2029, 1, 1, 0, 0); time = time.AddHours(1))
        {
            Assert.Equal(four.GetPrice(time), threeAndRest.GetPrice(time));
        }
    }

    [Fact]
    public void WhenWindowsOfTheTariffOverlap_ThenTheConstructorThrowsNamingBoth()
    {
        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => new Tariff(
            new TariffDefinition(1m, 0.5m, [Window(EveryDay, 22, 6, 0.2m), Window(TariffDays.Weekday, 5, 7, 0.3m)], Periods: [], Holidays: []), Zurich));
        Assert.Equal(
            "Windows overlap: window 1 (Weekday, Saturday, SundayAndHoliday 22:00 to 06:00) and window 2 (Weekday 05:00 to 07:00).", exception.Message);
    }

    [Fact]
    public void WhenCollectionsAreDefault_ThenTheDefaultPriceApplies()
    {
        // Arrange
        var withoutPeriods = Create(1m, 0.5m, default);
        var withoutWindows = Create(1m, 0.5m, [new TariffPeriod("Empty", 1, 1, 12, 31, default)]);

        // Act
        var first = withoutPeriods.GetPrice(Local(2026, 1, 14, 12, 0));
        var second = withoutWindows.GetPrice(Local(2026, 1, 14, 12, 0));

        // Assert
        Assert.Equal(new EnergyPrice(1m, 0.5m), first);
        Assert.Equal(new EnergyPrice(1m, 0.5m), second);
    }

    [Fact]
    public void WhenWindowsOverlapOnTheSameDayType_ThenTheConstructorThrowsNamingBoth()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31,
            Window(TariffDays.Weekday, 22, 6, 0.2m),
            Window(TariffDays.Weekday | TariffDays.Saturday, 5, 7, 0.3m));

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [period]));
        Assert.Contains("Winter", exception.Message);
        Assert.Contains("22:00", exception.Message);
        Assert.Contains("05:00", exception.Message);
    }

    [Fact]
    public void WhenWindowsOverlapOnlyOnDifferentDayTypes_ThenItIsAllowed()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31,
            Window(TariffDays.Weekday, 22, 6, 0.2m),
            Window(TariffDays.Saturday, 5, 7, 0.3m));

        // Act & Assert
        Assert.NotNull(Create(1m, 0.5m, [period]));
    }

    [Fact]
    public void WhenWindowsOverlapOverMidnight_ThenTheEveningPartsOverlap()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31,
            Window(TariffDays.Weekday, 22, 6, 0.2m),
            Window(TariffDays.Weekday, 23, 0, 0.3m));

        // Act & Assert
        Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [period]));
    }

    [Fact]
    public void WhenWindowsTouch_ThenItIsAllowed()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31,
            Window(TariffDays.Weekday, 22, 6, 0.2m),
            Window(TariffDays.Weekday, 6, 22, 0.3m));

        // Act & Assert
        Assert.NotNull(Create(1m, 0.5m, [period]));
    }

    [Fact]
    public void WhenPeriodsOverlap_ThenTheConstructorThrowsNamingBoth()
    {
        // Arrange
        var winter = Period("Winter", 10, 1, 3, 31);
        var spring = Period("Spring", 3, 15, 5, 31);

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [winter, spring]));
        Assert.Contains("Winter", exception.Message);
        Assert.Contains("Spring", exception.Message);
    }

    [Fact]
    public void WhenPeriodsOverlapAcrossTheNewYear_ThenTheConstructorThrows()
    {
        // Arrange
        var first = Period("First", 11, 1, 2, 1);
        var second = Period("Second", 1, 15, 3, 1);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [first, second]));
    }

    [Fact]
    public void WhenPeriodsAreAdjacent_ThenItIsAllowed()
    {
        // Arrange
        var first = Period("First", 10, 1, 3, 31);
        var second = Period("Second", 4, 1, 9, 30);
        var leapA = Period("A", 1, 1, 2, 28);
        var leapB = Period("B", 2, 29, 3, 1);

        // Act & Assert
        Assert.NotNull(Create(1m, 0.5m, [first, second]));
        Assert.NotNull(Create(1m, 0.5m, [leapA, leapB]));
    }

    [Fact]
    public void WhenPeriodOverlapsOnlyThroughTheLeapDay_ThenTheConstructorThrows()
    {
        // Arrange
        var first = Period("First", 1, 1, 2, 29);
        var second = Period("Second", 2, 29, 3, 31);

        // Act & Assert
        Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [first, second]));
    }

    [Theory]
    [InlineData(13, 1, 12, 31)]
    [InlineData(0, 1, 12, 31)]
    [InlineData(1, 32, 12, 31)]
    [InlineData(1, 0, 12, 31)]
    [InlineData(1, 1, 4, 31)]
    [InlineData(2, 30, 12, 31)]
    [InlineData(1, 1, 12, 32)]
    public void WhenPeriodDateDoesNotExist_ThenTheConstructorThrowsNamingThePeriod(int fromMonth, int fromDay, int toMonth, int toDay)
    {
        // Arrange
        var period = Period("Broken", fromMonth, fromDay, toMonth, toDay);

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [period]));
        Assert.Contains("Broken", exception.Message);
    }

    [Fact]
    public void WhenPeriodUses29February_ThenItIsAllowed()
    {
        // Arrange
        var period = Period("Leap", 2, 29, 2, 29);

        // Act & Assert
        Assert.NotNull(Create(1m, 0.5m, [period]));
    }

    [Fact]
    public void WhenWindowHasNoDayType_ThenTheConstructorThrowsNamingPeriodAndWindow()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31, Window((TariffDays)0, 8, 12, 0.3m));

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [period]));
        Assert.Contains("Winter", exception.Message);
        Assert.Contains("08:00", exception.Message);
    }

    [Fact]
    public void WhenWindowHasAnUnknownDayType_ThenTheConstructorThrows()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31, Window((TariffDays)64, 8, 12, 0.3m));

        // Act & Assert
        Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [period]));
    }

    [Fact]
    public void WhenWindowFromEqualsToExceptMidnight_ThenTheConstructorThrows()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31, Window(TariffDays.Weekday, 8, 8, 0.3m));

        // Act & Assert
        var exception = Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [period]));
        Assert.Contains("08:00", exception.Message);
    }

    [Fact]
    public void WhenWindowCoversTheWholeDay_ThenItOverlapsEveryOtherWindowOfTheDayType()
    {
        // Arrange
        var period = Period("Winter", 10, 1, 3, 31,
            Window(TariffDays.Weekday, 0, 0, 0.3m),
            Window(TariffDays.Weekday, 8, 9, 0.4m));

        // Act & Assert
        Assert.Throws<ArgumentException>(() => Create(1m, 0.5m, [period]));
    }

    [Fact]
    public void WhenArgumentsAreNull_ThenTheConstructorThrows()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => new Tariff(null!, Zurich));
        Assert.Throws<ArgumentNullException>(() => new Tariff(new TariffDefinition(1m, 1m, default, default, default), null!));
    }
}
