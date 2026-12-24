using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Prices.Periods;

/// <summary>The parts of the year in the section "Your prices" of the dialog.</summary>
public class PeriodSettingsTests
{
    [Fact]
    public async Task WhenANumberOfOneOfManyPartsOfTheYearIsNoNumber_ThenTheMistakeNamesItsPlace()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Windows = [new TariffWindowConfiguration { From = new TimeOnly(22, 0), To = new TimeOnly(6, 0), ImportPrice = 0.2m }];
        installation.Manager.Tariff.Periods = [new TariffPeriodConfiguration { FromMonth = 10, ToMonth = 3 }];
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.Prices, "FromDay", "first");
        await host.TypeAsync(EditSection.Prices, "ExportPrice", "a");
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "b", index: 1);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "c", index: 2);

        // Assert
        Assert.Equal(
            ["Period '1 Oct to 31 Mar': first day", "Period '1 Oct to 31 Mar': what you get", "What you pay", "Rest of the year, 22:00 to 06:00: what you pay"],
            host.GetProblems());
    }

    [Fact]
    public async Task WhenFourSeasonsAreEnteredByCopying_ThenOnlyTheirPricesHaveToBeTyped()
    {
        // Arrange: the whole year with another price in the night.
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation, "de-DE");
        var whole = (Rest(), host.Editor.FindAllById("energy-part-dates").Count, host.Editor.FindAllById("energy-week").Count);
        await host.ClickAsync("energy-add-time");
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0,20", index: 1);

        // Act: every copy is the next part of the year, in front of the rest.
        for (var copy = 0; copy < 3; copy++)
        {
            await host.ClickAsync(copy == 0 ? "energy-add-period" : "energy-copy-period", index: Math.Max(0, copy - 1));
            await host.TypeAsync(EditSection.Prices, "ImportPrice", $"0,3{copy + 1}", index: 2 * copy);
            await host.TypeAsync(EditSection.Prices, "ImportPrice", $"0,2{copy + 1}", index: 2 * copy + 1);
        }

        await host.SaveAsync();

        // Assert
        var tariff = installation.Manager.Tariff;
        Assert.Equal(("Whole year", 0, 0), whole);
        Assert.Equal("Rest of the year", Rest());
        Assert.Equal("1 Oct to 31 Dec", GetRestDates(host));
        Assert.Equal(4, host.Editor.FindAllById("energy-week").Count);
        Assert.Equal(
            ["1/1-3/31 0.31 0.21", "4/1-6/30 0.32 0.22", "7/1-9/30 0.33 0.23"],
            tariff.Periods.Select(period => string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{period.FromMonth}/{period.FromDay}-{period.ToMonth}/{period.ToDay} {period.ImportPrice} {period.Windows.Single().ImportPrice}")));
        Assert.Equal((0.30m, 0.20m), (tariff.ImportPrice, tariff.Windows.Single().ImportPrice));

        string Rest() => host.Editor.Find("[data-testid=energy-rest-of-year] .energy-part-name").Text();
    }

    [Fact]
    public async Task WhenAnotherPeriodIsAdded_ThenItHasTheTimesOfTheRestUntilTheyAreRemoved()
    {
        // Arrange
        const string warning = "Empty: as in the rest of the year, but all day. The other times of the rest of the year do not apply here.";
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Windows = [new TariffWindowConfiguration { From = new TimeOnly(7, 0), To = new TimeOnly(21, 0), ImportPrice = 0.35m }];
        await using var host = new EditorTestHost(installation);

        // Act
        await host.ClickAsync("energy-add-period");
        var week = host.Editor.FindAll("[data-testid=energy-week] .energy-week-bar")[0].GetAttribute("aria-label");
        var atFirst = host.GetHelpTexts();
        await host.ClickAsync("energy-remove-time");
        var withOwnPrice = host.GetHelpTexts();
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "");

        // Assert
        Assert.Equal("Mon to Fri. 00:00 to 07:00: 0.30, the price at every other time; 07:00 to 21:00: 0.35; 21:00 to 24:00: 0.30, the price at every other time", week);
        Assert.DoesNotContain(warning, atFirst);
        Assert.DoesNotContain(warning, withOwnPrice);
        Assert.Single(host.GetHelpTexts(), text => text == warning);
    }

    [Fact]
    public async Task WhenAPeriodEndsOn28February_ThenTheLeapDayIsOfferedAtItsField()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Periods = [new TariffPeriodConfiguration { FromMonth = 12, ToMonth = 2, ToDay = 28 }];
        await using var host = new EditorTestHost(installation);
        var offers = host.Editor.FindAllById("energy-leap-day").Select(offer => offer.Text()).ToArray();

        // Act: in the line of the rest, so the period does not have to be opened.
        await host.ClickAsync("energy-add-leap-day", index: 1);
        var remaining = host.Editor.FindAllById("energy-leap-day").Count;
        await host.SaveAsync();

        // Assert
        Assert.Equal(
            [
                "In leap years, 29 February has the prices of the rest of the year. Add 29 February to this period",
                "29 February is only here because the period '1 Dec to 28 Feb' ends one day before it. Add it to that period"
            ],
            offers);
        Assert.Equal((0, 29), (remaining, installation.Manager.Tariff.Periods[0].ToDay));
        Assert.Equal(host.Editor.Find("[data-testid=energy-rest-of-year] [data-testid=energy-part-toggle]").Id, host.FocusedFields.Last());
    }

    [Fact]
    public async Task WhenThePeriodsCoverTheWholeYear_ThenTheDialogSaysSoAndOffersNoOtherOne()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Periods = [new TariffPeriodConfiguration { Name = "Winter", FromMonth = 10, ToMonth = 3 }];
        installation.Manager.Tariff.Windows = [new TariffWindowConfiguration { To = new TimeOnly(6, 0), ImportPrice = 0.2m }];
        await using var host = new EditorTestHost(installation);
        var rest = GetRestDates(host);

        // Act
        await host.ClickAsync("energy-add-period");
        var partly = GetRestDates(host);
        await host.ClickAsync("energy-add-period");
        var (covered, explanation) = (GetRestDates(host), host.Editor.Text("energy-rest-without-days"));
        var offers = host.Editor.FindAllById("energy-add-period").Count + host.Editor.FindAllById("energy-copy-period").Count;
        await host.ClickAsync("energy-remove", index: host.Editor.FindAllById("energy-remove").Count - 1);

        // Assert
        Assert.Equal(("1 Apr to 30 Sep", "1 Jul to 30 Sep", 0), (rest, partly, offers));
        Assert.Equal("No days, because the periods cover the whole year", covered);
        Assert.Equal(
            "The times in this box do not apply. Its two prices only apply where a period has none of its own. To add another period, make one of them shorter.", explanation);
        Assert.Equal("1 Oct to 31 Mar", GetRestDates(host));
    }

    [Fact]
    public async Task WhenAPeriodHasNoPriceOfItsOwn_ThenItShowsTheOneOfTheRestOfTheYear()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Periods = [new TariffPeriodConfiguration { FromMonth = 10, ToMonth = 3, ExportPrice = 0.05m }];
        await using var host = new EditorTestHost(installation);

        // Act
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.35", index: 1);
        var (input, week) = (host.FindInput(EditSection.Prices, "ImportPrice"), host.Editor.FindAll("[data-testid=energy-week] .energy-week-bar")[0].GetAttribute("aria-label"));
        var (value, placeholder) = (input.GetAttribute("value"), input.GetAttribute("placeholder"));
        await host.SaveAsync();

        // Assert
        Assert.Equal(("", "0.35"), (value, placeholder));
        Assert.Equal("Mon to Fri. 00:00 to 24:00: 0.35, the price at every other time", week);
        Assert.Contains("Empty: as in the rest of the year.", host.GetHelpTexts());
        Assert.Equal((null, 0.05m), (installation.Manager.Tariff.Periods[0].ImportPrice, installation.Manager.Tariff.Periods[0].ExportPrice));
    }

    [Fact]
    public async Task WhenADateIsTypedIntoAnotherPeriod_ThenTheMistakeIsAtThisField()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Periods =
            [new TariffPeriodConfiguration { ToMonth = 3, ToDay = 30 }, new TariffPeriodConfiguration { Name = "Summer", FromMonth = 3, FromDay = 31, ToMonth = 9, ToDay = 30 }];
        await using var host = new EditorTestHost(installation);
        var wasValid = host.Editor.Instance.IsValid;

        // Act
        await host.TypeAsync(EditSection.Prices, "ToDay", "31");

        // Assert
        Assert.True(wasValid);
        Assert.Contains("This day is already in 'Summer' (31 Mar to 30 Sep). Change one of the two.", host.Editor.FindAllById("energy-period")[0].Text(), StringComparison.Ordinal);
        Assert.Equal(["Period '1 Jan to 31 Mar': last day", "Period 'Summer': first day"], host.GetProblems());
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("32", "32")]
    [InlineData("0", "0")]
    [InlineData("1.5", "1.5")]
    public async Task WhenADayIsNoDay_ThenWhatWasTypedStaysAndIsRejected(string text, string shown)
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Periods = [new TariffPeriodConfiguration { FromMonth = 12, ToMonth = 2, ToDay = 28 }];
        await using var host = new EditorTestHost(installation);

        // Act: another edit renders the fields again.
        await host.TypeAsync(EditSection.Prices, "ToDay", text);
        await host.TypeAsync(EditSection.Prices, "Name", "Winter");
        var (value, problems) = (host.FindInput(EditSection.Prices, "ToDay").GetAttribute("value"), host.GetProblems());
        await host.TypeAsync(EditSection.Prices, "ToDay", "15");
        await host.SaveAsync();

        // Assert
        Assert.Equal(shown, value);
        Assert.Equal(["Period 'Winter': last day"], problems);
        Assert.Equal(15, installation.Manager.Tariff.Periods[0].ToDay);
    }

    private static string GetRestDates(EditorTestHost host) => host.Editor.Find("[data-testid=energy-rest-of-year] [data-testid=energy-part-dates]").Text();
}
