using HomeBlaze.Energy.Blazor.Editing.Drafts.Tariffs;
using HomeBlaze.Energy.Blazor.Editing.Prices;
using HomeBlaze.Energy.Blazor.Editing.Prices.Periods;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Prices.Periods;

public class PeriodEditingTests
{
    [Fact]
    public void WhenThreePeriodsAreAddedToTheWholeYear_ThenThereAreFourSeasonsWithTheSameTimesAndPrices()
    {
        // Arrange
        var tariff = CreateTariff();
        (tariff.ImportPrice, tariff.ExportPrice) = (0.3m, 0.08m);
        PeriodEditing.AddWindow(tariff).ImportPrice = 0.2m;

        // Act
        var copies = Enumerable.Range(0, 3).Select(_ => PeriodEditing.AddPeriod(tariff)).ToArray();

        // Assert
        Assert.Equal(["1 Jan to 31 Mar", "1 Apr to 30 Jun", "1 Jul to 30 Sep"], tariff.Periods.Select(PriceText.GetName));
        Assert.Equal(copies, tariff.Periods);
        Assert.Equal("1 Oct to 31 Dec", DescribeRest(tariff));
        Assert.All(tariff.Periods, period =>
        {
            Assert.Equal((0.3m, 0.08m), (period.ImportPrice, period.ExportPrice));
            var window = Assert.Single(period.Windows);
            Assert.Equal(("22:00 to 06:00", 0.2m), (PriceText.GetTime(window), window.ImportPrice));
            Assert.NotSame(tariff.Windows[0], window);
        });
    }

    [Fact]
    public void WhenAPeriodIsCopied_ThenTheCopyFollowsItWithItsPricesButNotItsName()
    {
        // Arrange: days are free before and after it.
        var tariff = CreateTariff(new PeriodDraft { Name = "Winter", FromMonth = 11, ToMonth = 2, ToDay = 29, ExportPrice = 0.1m }, new PeriodDraft { FromMonth = 7, ToMonth = 7 });

        // Act
        var copy = PeriodEditing.CopyPeriod(tariff, tariff.Periods.Single(period => period.Name == "Winter"))!;

        // Assert
        Assert.Equal((null, null, 0.1m), (copy.Name, copy.ImportPrice, copy.ExportPrice));
        Assert.Equal("1 Mar to 31 May", PriceText.GetName(copy));
        Assert.Equal(["1 Mar to 31 May", "1 Jul to 31 Jul", "Winter"], tariff.Periods.Select(PriceText.GetName));
        Assert.Equal("1 Jun to 30 Jun and 1 Aug to 31 Oct", DescribeRest(tariff));
    }

    [Theory]
    [InlineData("1/1 8/31", "1 Sep to 30 Nov")]
    [InlineData("1/1 9/30", "1 Oct to 31 Dec")]
    [InlineData("1/1 11/30", "1 Dec to 31 Dec")]
    [InlineData("3/1 11/30", "1 Dec to 29 Feb")]
    [InlineData("4/1 10/31", "1 Nov to 31 Jan")]
    [InlineData("6/15 11/29", "30 Nov to 29 Feb")]
    [InlineData("1/1 12/30", "31 Dec")]
    [InlineData("12/1 2/28", "1 Mar to 31 May")]
    [InlineData("12/1 2/27", "28 Feb to 27 May")]
    public void WhenAPeriodIsAdded_ThenItHasTheNextFreeDaysButAtMostThreeMonths(string dates, string expected)
    {
        // Arrange
        var tariff = CreateTariff(CreatePeriod(dates));

        // Act
        var period = PeriodEditing.AddPeriod(tariff)!;

        // Assert
        Assert.Equal(expected, PriceText.GetTime((new DateOnly(2000, period.FromMonth, (int)period.FromDay!), new DateOnly(2000, period.ToMonth, (int)period.ToDay!))));
    }

    [Fact]
    public void WhenAPeriodIsAdded_ThenItStartsWithThePricesAndTimesOfTheRestOfTheYear()
    {
        // Arrange
        var tariff = CreateTariff(new PeriodDraft { FromMonth = 1, ToMonth = 3, ImportPrice = 0.5m });
        (tariff.ImportPrice, tariff.ExportPrice) = (0.22m, 0.08m);
        tariff.Windows.Add(new WindowDraft(new TimeOnly(7, 0), new TimeOnly(21, 0)) { ImportPrice = 0.30m });

        // Act
        var period = PeriodEditing.AddPeriod(tariff)!;

        // Assert
        Assert.Equal((0.22m, 0.08m), (period.ImportPrice, period.ExportPrice));
        var window = Assert.Single(period.Windows);
        Assert.Equal(("07:00 to 21:00", 0.30m), (PriceText.GetTime(window), window.ImportPrice));
        Assert.NotSame(tariff.Windows[0], window);
    }

    [Fact]
    public void WhenWinterUntil28FebruaryIsCopiedUntilNothingIsLeft_ThenNoPeriodStartsOnTheLeapDay()
    {
        // Arrange
        var tariff = CreateTariff(CreatePeriod("12/1 2/28"));

        // Act
        while (PeriodEditing.AddPeriod(tariff) is not null)
        {
            // Adds the next one.
        }

        // Assert: the leap day alone is no period that anybody wants.
        Assert.Equal(["1 Mar to 31 May", "1 Jun to 31 Aug", "1 Sep to 30 Nov", "1 Dec to 28 Feb"], tariff.Periods.Select(PriceText.GetName));
        Assert.Equal("29 Feb", DescribeRest(tariff));
        Assert.True(YearDays.LeavesOutLeapDay(tariff.Periods[^1], tariff.Periods));
    }

    [Theory]
    [InlineData("12/1 2/28", "3/1 5/31", true)]
    [InlineData("12/1 2/28", "2/29 5/31", false)]
    [InlineData("12/1 2/29", "3/1 5/31", false)]
    [InlineData("12/1 2/27", "3/1 5/31", false)]
    [InlineData("12/1 0/0", "3/1 5/31", false)]
    public void WhenAPeriodEndsInFebruary_ThenOnlyOneThatLeavesOutAFreeLeapDayIsFound(string dates, string otherDates, bool expected)
    {
        // Arrange
        var tariff = CreateTariff(CreatePeriod(dates), CreatePeriod(otherDates));
        var period = tariff.Periods.Single(period => period.FromMonth == 12);

        // Act & Assert
        Assert.Equal(expected, YearDays.LeavesOutLeapDay(period, tariff.Periods));
    }

    [Fact]
    public void WhenNoDayIsFree_ThenNothingIsAddedOrCopied()
    {
        // Arrange
        var tariff = CreateTariff(new PeriodDraft { FromMonth = 10, ToMonth = 3 }, new PeriodDraft { FromMonth = 4, ToMonth = 9, ToDay = 30 });

        // Act & Assert
        Assert.Null(PeriodEditing.AddPeriod(tariff));
        Assert.Null(PeriodEditing.CopyPeriod(tariff, tariff.Periods[0]));
        Assert.Equal(2, tariff.Periods.Count);
        Assert.Equal("", DescribeRest(tariff));
    }

    [Fact]
    public void WhenTheDatesOfAPeriodAreNotValidYet_ThenAnotherOneCanStillBeAdded()
    {
        // Arrange
        var tariff = CreateTariff(new PeriodDraft { FromMonth = 4, FromDay = 0, ToMonth = 6, ToDay = 30 });

        // Act
        var period = PeriodEditing.CopyPeriod(tariff, tariff.Periods[0]);

        // Assert
        Assert.Equal("1 Jan to 31 Mar", PriceText.GetTime(period!));
    }

    [Fact]
    public void WhenTimesAreAdded_ThenTheNightComesFirstAndThenWhatIsLeft()
    {
        // Arrange
        var period = new PeriodDraft();

        // Act
        PeriodEditing.AddWindow(period);
        PeriodEditing.AddWindow(period);
        PeriodEditing.AddWindow(period);

        // Assert: the owner has to change the third one, because nothing is left for it.
        Assert.Equal(["22:00 to 06:00", "06:00 to 22:00", "22:00 to 06:00"], period.Windows.Select(PriceText.GetTime));
        Assert.All(period.Windows, window => Assert.Null(window.ImportPrice));
    }

    [Fact]
    public void WhenAWinterEndsOnTheLastDayOfAShortFebruary_ThenTheLeapDayIsInTheRestOfTheYear()
    {
        // Arrange
        var tariff = CreateTariff(new PeriodDraft { FromMonth = 11, ToMonth = 2, ToDay = 28 }, new PeriodDraft { FromMonth = 3, ToMonth = 10, ToDay = 31 });

        // Act & Assert
        Assert.Equal("29 Feb", DescribeRest(tariff));
    }

    [Fact]
    public void WhenTheRestOfTheYearHasSeveralParts_ThenTheOneOverTheNewYearIsOnePart()
    {
        // Arrange
        var tariff = CreateTariff(
            new PeriodDraft { FromMonth = 2, ToMonth = 3 }, new PeriodDraft { FromMonth = 5, ToMonth = 6, ToDay = 30 }, new PeriodDraft { FromMonth = 8, ToMonth = 10 });

        // Act & Assert
        Assert.Equal("1 Nov to 31 Jan, 1 Apr to 30 Apr and 1 Jul to 31 Jul", DescribeRest(tariff));
        Assert.Equal("Rest of the year", PriceText.GetRestName(tariff));
        Assert.Equal("Whole year", PriceText.GetRestName(CreateTariff()));
    }

    private static TariffDraft CreateTariff(params PeriodDraft[] periods) =>
        new(new TariffConfiguration { Periods = [.. periods.Select(period => period.ToConfiguration())] });

    // With the months and days of the first and the last day, such as "10/1 3/31".
    private static PeriodDraft CreatePeriod(string dates)
    {
        var numbers = dates.Replace(' ', '/').Split('/').Select(int.Parse).ToArray();
        return new PeriodDraft { FromMonth = numbers[0], FromDay = numbers[1], ToMonth = numbers[2], ToDay = numbers[3] };
    }

    private static string DescribeRest(TariffDraft tariff) => PriceText.GetTimes(YearDays.GetUncovered(tariff.Periods));
}
