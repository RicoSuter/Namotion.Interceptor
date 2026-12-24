using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Site;
using MudBlazor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Energy.Blazor.Tests;

public class EnergyManagerPageTests
{
    [Fact]
    public async Task WhenThereAreResults_ThenThePageStartsWithTheOverview()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal(["Overview", "Charging", "Day", "Check"], page.FindAll("[role=tab]").Select(tab => tab.Text()));
        Assert.Equal(["What would I save?", "Right now"], page.FindAll("h2").Select(heading => heading.Text()));
        Assert.Equal("Simulation, nothing is controlled", page.Text("energy-control-label"));
        Assert.Empty(page.Find("[data-testid=energy-status]").Children);
    }

    [Theory]
    [InlineData("charging", "What would change for my cars?")]
    [InlineData("day", "A day in detail")]
    [InlineData("check", "How reliable is this?")]
    [InlineData("unknown", "What would I save?")]
    public async Task WhenTheAddressHasATab_ThenThisTabIsOpen(string tab, string heading)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act & Assert
        Assert.Equal(heading, host.RenderPage(tab).FindAll("h2")[0].Text());
    }

    [Fact]
    public async Task WhenATabIsOpened_ThenItIsInTheAddressAndTheBackButtonOfTheBrowserLeavesIt()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var page = host.RenderPage();
        var overview = host.Navigation.Uri;

        // Act
        await page.FindAll("[role=tab]")[1].ClickAsync();
        var charging = (host.Navigation.Uri, page.FindAll("h2")[0].Text());
        host.Navigation.NavigateTo(overview);

        // Assert
        Assert.Equal(($"{overview}?tab=charging", "What would change for my cars?"), charging);
        Assert.Equal("What would I save?", page.FindAll("h2")[0].Text());
    }

    [Theory]
    [InlineData("charging")]
    [InlineData("day")]
    [InlineData("check")]
    public async Task WhenThePageIsLeft_ThenItDoesNotNavigateAnymore(string tab)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var page = host.RenderPage(tab);
        var address = host.Navigation.Uri;
        var count = 0;
        host.Navigation.LocationChanged += (_, _) => count++;

        // Act: the panels are removed one by one, and the tabs report another open one each time.
        foreach (var panel in page.FindComponents<MudTabPanel>().Reverse())
        {
            await page.InvokeAsync(() => panel.Instance.DisposeAsync().AsTask());
        }

        // Assert
        Assert.Equal((0, address), (count, host.Navigation.Uri));
    }

    [Fact]
    public async Task WhenAMessageIsLong_ThenAPhoneShowsItsBeginningAndOpensItOnATap()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Manager.StatusMessage = "Recorded values are missing.";
        var page = host.RenderPage();
        var isOpen = page.Find("[data-testid=energy-message] button[aria-expanded]").GetAttribute("aria-expanded");

        // Act
        await page.Find("[data-testid=energy-message] button[aria-expanded]").ClickAsync();

        // Assert
        Assert.Equal("false", isOpen);
        Assert.Equal("true", page.Find("[data-testid=energy-message] button[aria-expanded]").GetAttribute("aria-expanded"));
    }

    [Theory]
    [InlineData("charging")]
    [InlineData("day")]
    [InlineData("check")]
    public async Task WhenThereIsAProblem_ThenItIsVisibleOnEveryTab(string tab)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Manager.StatusMessage = "Recorded values are missing.";

        // Act & Assert
        Assert.StartsWith("Recorded values are missing.", host.RenderPage(tab).Text("energy-message"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.15, true)]
    public async Task WhenTheResultsAreDoubtful_ThenTheTabWithTheCheckIsMarked(double negativeConsumption, bool isMarked)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { NegativeConsumption = (decimal)negativeConsumption });

        // Act
        var tab = host.RenderPage().FindAll("[role=tab]")[3];

        // Assert
        Assert.Equal(isMarked ? "Check , needs attention" : "Check", tab.Text());
    }

    [Fact]
    public async Task WhenTheFirstResultsAreCalculated_ThenOnlyTheProgressIsShown()
    {
        // Arrange
        await using var host = new EnergyPageTestHost();
        host.Manager.Progress = 0.45m;
        host.Manager.StatusMessage = "Simulating the recorded days.";

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("Calculating the recorded days 45%", page.Text("energy-progress"));
        Assert.Empty(page.FindAll("h2"));
    }

    [Fact]
    public async Task WhenResultsAreCalculatedAgain_ThenThePreviousNumbersStayWithANote()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Manager.Progress = 0.2m;

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Contains("still from before the last change", page.Text("energy-progress"), StringComparison.Ordinal);
        Assert.Equal("$12.00", page.Text("energy-saving"));
    }

    [Fact]
    public async Task WhenNothingIsRecordedYet_ThenThePageSaysWhatItWaitsFor()
    {
        // Arrange
        await using var host = new EnergyPageTestHost();
        host.Manager.Status = ServiceStatus.Starting;
        host.Manager.StatusMessage = "Waiting for recorded values.";

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("Waiting for recorded values. Open the settings", page.Text("energy-message"));
        Assert.Single(page.FindAll("[data-testid=energy-message] [role=progressbar]"));
        Assert.Empty(page.FindAll("h2"));
    }

    [Fact]
    public async Task WhenTheConfigurationIsInvalid_ThenTheProblemIsAtTheTopAndThePreviousResultsStay()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Manager.Status = ServiceStatus.Error;
        host.Manager.StatusMessage = "Tariff: ImportPrice is missing.";
        host.Manager.Tariff.ImportPrice = null;

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("\"What you pay\" is still needed in the settings. The numbers are still from before this problem. Open \"Your prices\" in the settings Details Tariff: ImportPrice is missing.", page.Text("energy-error"));
        Assert.Equal(4, page.FindAll("[role=tab]").Count);
    }

    [Fact]
    public async Task WhenTheEnergyManagerHasNoSettingsYet_ThenThePageOffersToSetItUpInsteadOfAnError()
    {
        // Arrange
        await using var host = new EnergyPageTestHost();
        host.Manager.Loads = [];
        host.Manager.Site = new EnergySite();
        host.Manager.Tariff = new TariffConfiguration();
        host.Manager.Status = ServiceStatus.Error;
        host.Manager.StatusMessage = "Site: GridMeters is empty. At least one grid meter is required.";

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Empty(page.FindAllById("energy-error"));
        Assert.Equal(
            "This energy manager is not set up yet. It needs to know your meters, your wallbox and your prices. Set it up",
            page.Text("energy-not-set-up"));
    }

    [Theory]
    [InlineData("energy-settings")]
    [InlineData("energy-open-settings")]
    public async Task WhenTheSettingsAreOpenedFromThePage_ThenTheDialogOfTheEnergyManagerIsShown(string testId)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Manager.StatusMessage = "Recorded values are missing.";
        var page = host.RenderPage();

        // Act
        await page.Find($"[data-testid={testId}]").ClickAsync();

        // Assert
        Assert.Equal(1, host.OpenedDialogCount);
    }

    [Fact]
    public async Task WhenRecordedValuesAreMissing_ThenTheMessageIsShownWithTheResults()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.Manager.StatusMessage = "Recorded values are missing.";

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Equal("Recorded values are missing. Open the settings", page.Text("energy-message"));
    }

    [Fact]
    public async Task WhenTheResultsStandStill_ThenTheirAgeAppearsAndGrowsWithoutAnotherUpdate()
    {
        // Arrange: the results are 3 min old, up to 8 min are normal.
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var page = host.RenderPage();
        Assert.Empty(page.FindAllById("energy-age"));

        // Act
        host.Time.Advance(TimeSpan.FromMinutes(6));
        await page.WaitForElementAsync("[data-testid=energy-age]", TestTimeouts.Default);
        var first = page.Text("energy-age");
        host.Time.Advance(TimeSpan.FromMinutes(60));
        await page.WaitForStateAsync(() => page.Text("energy-age") != first, TestTimeouts.Default);

        // Assert
        Assert.Equal("The results are 9 min old, from 14:00. Nothing newer was recorded or calculated.", first);
        Assert.Equal("The results are 1 h 9 min old, from 14:00. Nothing newer was recorded or calculated.", page.Text("energy-age"));
    }

    [Fact]
    public async Task WhenTheClockIsBehindTheResults_ThenNoAgeIsShown()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(to: TestResults.Now.AddHours(1)));

        // Act
        var page = host.RenderPage();

        // Assert
        Assert.Empty(page.FindAllById("energy-age"));
    }

    [Fact]
    public async Task WhenNewResultsArrive_ThenThePageShowsThem()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var page = host.RenderPage();

        // Act
        EnergyPageTestHost.Publish(host.Manager, TestResults.Create(costWith: 30m));

        // Assert: rendered by another thread, which has the currency of the machine.
        await page.WaitForAssertionAsync(() => Assert.EndsWith("19.00", page.Text("energy-saving"), StringComparison.Ordinal), TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenThereIsOneManager_ThenThereIsNoComparison()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());

        // Act
        var page = host.RenderPage("check");

        // Assert
        Assert.Empty(page.FindAllById("energy-comparison"));
    }

    [Fact]
    public async Task WhenThereAreSeveralManagers_ThenTheirCostsWithTheStoredEnergyAreCompared()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.AddManager("Other", TestResults.Create(costWith: 49.9m, batteryChangeWith: 0m, missingEnergyWith: 0m));
        host.AddManager("Third", results: null);

        // Act
        var page = host.RenderPage("check");

        // Assert: 37 plus 1 for the 4 kWh that the battery has less.
        var rows = page.FindAllById("energy-comparison-row").Select(row => row.Text()).ToArray();
        Assert.Equal(3, rows.Length);
        Assert.StartsWith("Energy (this one) Cost $38.00 Saving $12.00", rows[0], StringComparison.Ordinal);
        Assert.StartsWith("Other Cost $49.90 Saving about zero", rows[1], StringComparison.Ordinal);
        Assert.Equal("Third No results yet", rows[2]);
    }

    [Fact]
    public async Task WhenAManagerHasItsOwnCurrency_ThenEveryAmountOfItsPageHasIt()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create() with { Sessions = [TestResults.Session()] });
        host.Manager.Tariff.Currency = "CHF";

        // Act: one after the other, because all pages follow the same address.
        var saving = host.RenderPage().Find("[data-testid=energy-page]").Text();
        var session = host.RenderPage("charging").Find("[data-testid=energy-page]").Text();
        var reliability = host.RenderPage("check").Find("[data-testid=energy-page]").Text();

        // Assert
        Assert.Contains("CHF 12.00", saving, StringComparison.Ordinal);
        Assert.Contains("CHF 2.40", session, StringComparison.Ordinal);
        Assert.Contains("Cost of these days CHF ", reliability, StringComparison.Ordinal);
        Assert.All([saving, session, reliability], text => Assert.DoesNotContain("$", text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhenManagersHaveDifferentCurrencies_ThenTheirAmountsAreShownButNotCompared()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.AddManager("Other", TestResults.Create()).Tariff.Currency = "CHF";
        var third = host.AddManager("Third", results: null);
        third.Tariff.Currency = "SEK";

        // Act
        var page = host.RenderPage("check");

        // Assert
        var rows = page.FindAllById("energy-comparison-row").Select(row => row.Text()).ToArray();
        Assert.StartsWith("Energy (this one) Cost $38.00 Saving $12.00", rows[0], StringComparison.Ordinal);
        Assert.StartsWith("Other Cost CHF 38.00 Saving CHF 12.00", rows[1], StringComparison.Ordinal);
        Assert.Equal("Third No results yet", rows[2]);
        Assert.StartsWith(
            "All energy managers They have different currencies, so do not compare their costs and savings with each other.",
            page.Text("energy-comparison"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenAManagerNamesTheCurrencyOfTheComputer_ThenItIsTheSameAsWithoutASetting()
    {
        // Arrange: one without results has nothing to compare.
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.AddManager("Other", TestResults.Create()).Tariff.Currency = "usd";
        host.AddManager("Third", results: null).Tariff.Currency = "CHF";

        // Act & Assert
        Assert.StartsWith(
            "Which settings are the best? All energy managers of this installation. Compare them only over the same days.",
            host.RenderPage("check").Text("energy-comparison"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3200, "3.2 kWh less")]
    [InlineData(-300, "0.3 kWh more")]
    [InlineData(20, "the same")]
    public async Task WhenManagersAreCompared_ThenTheEnergyOfTheCarsIsMoreOrLess(int missingEnergy, string expected)
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create(missingEnergyWith: missingEnergy));
        host.AddManager("Other", results: null);

        // Act & Assert
        Assert.Contains($"Energy in the cars {expected} ", host.RenderPage("check").FindAllById("energy-comparison-row")[0].Text(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenManagersAreCompared_ThenEveryNumberHasAHeaderAlsoForAScreenReader()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.AddManager("Other", TestResults.Create());

        // Act
        var table = host.RenderPage("check").Find("[data-testid=energy-comparison] table");

        // Assert
        var headers = table.QuerySelectorAll("thead th[scope=col][role=columnheader]").Select(header => header.Text()).ToArray();
        Assert.Equal(["Energy manager", "Cost", "Saving", "Own solar power used", "Energy in the cars", "Deviation", "Time"], headers);
        Assert.All(table.QuerySelectorAll("tbody tr"), row => Assert.Equal(headers.Length, row.QuerySelectorAll("th[scope=row], td").Length));
        Assert.DoesNotContain(table.QuerySelectorAll("[aria-hidden]"), element => element.ClassName != "energy-managers-label");
    }

    [Fact]
    public async Task WhenAManagerIsAddedWhileThePageIsOpen_ThenTheNextResultsBringTheComparison()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        var page = host.RenderPage("check");

        // Act
        host.AddManager("Other", TestResults.Create());
        EnergyPageTestHost.Publish(host.Manager, TestResults.Create(costWith: 30m));

        // Assert
        await page.WaitForAssertionAsync(() => Assert.Equal(2, page.FindAllById("energy-comparison-row").Count), TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenAManagerIsAddedWhileTheShownOneHasNoResults_ThenTheComparisonAppearsWithinAMinute()
    {
        // Arrange
        await using var host = new EnergyPageTestHost();
        var page = host.RenderPage();
        Assert.Empty(page.FindAllById("energy-comparison"));

        // Act
        host.AddManager("Other", TestResults.Create());
        host.Time.Advance(TimeSpan.FromMinutes(1));

        // Assert
        await page.WaitForAssertionAsync(() => Assert.Equal(2, page.FindAllById("energy-comparison-row").Count), TestTimeouts.Default);
    }
}
