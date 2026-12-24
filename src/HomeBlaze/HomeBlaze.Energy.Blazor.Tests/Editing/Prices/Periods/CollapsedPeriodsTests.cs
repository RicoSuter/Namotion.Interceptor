using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;
using HomeBlaze.Energy.Tariffs;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Prices.Periods;

/// <summary>Every part of the year is one line that is opened to edit it.</summary>
public class CollapsedPeriodsTests
{
    private const string Closed = "closed";
    private const string Opened = "open";

    [Fact]
    public async Task WhenThereArePeriods_ThenEveryPartOfTheYearIsOneClosedLine()
    {
        // Arrange: without a name, the dates are the name.
        var installation = CreateInstallation(
            new TariffPeriodConfiguration { Name = "Spring", FromMonth = 3, ToMonth = 5, ImportPrice = 0.25m },
            new TariffPeriodConfiguration { FromMonth = 12, ToMonth = 2, ToDay = 29, Windows = [CreateWindow(22, 6, 0.4m)] });

        // Act
        await using var host = new EditorTestHost(installation);

        // Assert
        Assert.Equal([Closed, Closed, Closed], GetStates(host));
        Assert.Equal(
            ["Spring 1 Mar to 31 May", "1 Dec to 29 Feb", "Rest of the year 1 Jun to 30 Nov"],
            GetToggles(host).Select(toggle => GetReferenced(host, toggle, "aria-labelledby").Text()));
        Assert.Equal(
            [
                "Mon to Fri. 00:00 to 24:00: 0.25",
                "Mon to Fri. 00:00 to 06:00: 0.40; 06:00 to 22:00: 0.30; 22:00 to 24:00: 0.40",
                "Mon to Fri. 00:00 to 24:00: 0.30"
            ],
            GetToggles(host).Select(toggle => GetReferenced(host, toggle, "aria-describedby").QuerySelector("[role=img]")!.GetAttribute("aria-label")));
        Assert.All(GetToggles(host), toggle => Assert.NotNull(GetReferenced(host, toggle, "aria-controls")));
    }

    [Fact]
    public async Task WhenThereIsOnlyTheWholeYear_ThenItIsOpenAndCannotBeClosed()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation());

        // Act & Assert
        Assert.Empty(GetToggles(host));
        Assert.False(host.Editor.Find("[data-testid=energy-part-content]").HasAttribute("hidden"));
    }

    [Fact]
    public async Task WhenPeriodsAreAdded_ThenTheyAreOpenAndTheRestIsClosed()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation());

        // Act
        await host.ClickAsync("energy-add-period");
        var first = GetStates(host);
        await host.ClickAsync("energy-part-toggle");
        await host.ClickAsync("energy-copy-period");

        // Assert: the copy comes after the one that the owner has closed.
        Assert.Equal([Opened, Closed], first);
        Assert.Equal([Closed, Opened, Closed], GetStates(host));
    }

    [Fact]
    public async Task WhenTheOwnerOpensAPart_ThenItStaysThatWayDuringEditsAndInOtherSections()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation(CreatePeriod(1, 3), CreatePeriod(4, 5)));

        // Act
        await host.ClickAsync("energy-part-toggle", index: 1);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.5", index: 1);
        await host.ClickAsync("energy-edit-tab-general");
        await host.TypeAsync(EditSection.General, "Title", "Another");
        await host.ClickAsync("energy-edit-tab-prices");
        var edited = GetStates(host);
        var bar = host.Editor.FindAllById("energy-part-prices").Count;
        await host.ClickAsync("energy-part-toggle", index: 1);

        // Assert: an open part shows the whole week instead of its line.
        Assert.Equal([Closed, Opened, Closed], edited);
        Assert.Equal(2, bar);
        Assert.Equal([Closed, Closed, Closed], GetStates(host));
    }

    [Fact]
    public async Task WhenAPartHasAProblemAsTheDialogOpens_ThenItIsOpenUntilTheOwnerClosesIt()
    {
        // Arrange: a time without a price, and the rest without one of its own.
        var installation = CreateInstallation(CreatePeriod(1, 3), CreatePeriod(4, 5, CreateWindow(22, 6, price: null)));
        installation.Manager.Tariff.ExportPrice = null;
        await using var host = new EditorTestHost(installation);
        var atFirst = GetStates(host);

        // Act
        await host.ClickAsync("energy-part-toggle", index: 2);
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.2", index: 2);

        // Assert: one that is corrected stays open.
        Assert.Equal([Closed, Opened, Opened], atFirst);
        Assert.Equal([Closed, Opened, Closed], GetStates(host));
        Assert.Equal(["Edit", "Close", "Fill in"], GetActions(host));
    }

    [Fact]
    public async Task WhenAnEditGivesAnotherPartAProblem_ThenThisOneStaysClosedAndItsLineSaysIt()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation(
            new TariffPeriodConfiguration { Name = "Spring", ToMonth = 3, ToDay = 30 }, new TariffPeriodConfiguration { Name = "Summer", FromMonth = 3, FromDay = 31, ToMonth = 5 }));
        await host.ClickAsync("energy-part-toggle", index: 1);
        var before = GetActions(host);

        // Act
        await host.TypeAsync(EditSection.Prices, "FromDay", "30", index: 1);
        var (states, actions) = (GetStates(host), GetActions(host));
        var name = GetReferenced(host, GetToggles(host)[0], "aria-labelledby").Text();
        await host.TypeAsync(EditSection.Prices, "FromDay", "31", index: 1);

        // Assert: a screen reader hears it with the name.
        Assert.Equal(["Edit", "Close", "Edit"], before);
        Assert.Equal([Closed, Opened, Closed], states);
        Assert.Equal(["Correct", "Close", "Edit"], actions);
        Assert.Equal("Spring 1 Jan to 30 Mar , has a mistake", name);
        Assert.Equal(before, GetActions(host));
    }

    [Fact]
    public async Task WhenTheCurrencyHasAProblem_ThenNoPartOfTheYearIsOpened()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation(CreatePeriod(1, 3)));

        // Act
        await host.TypeAsync(EditSection.Prices, "Currency", "E");

        // Assert
        Assert.False(host.Editor.Instance.IsValid);
        Assert.Equal([Closed, Closed], GetStates(host));
    }

    [Fact]
    public async Task WhenALinkLeadsToAClosedPeriod_ThenItIsOpenWhenItsFieldGetsTheFocus()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation(
            new TariffPeriodConfiguration { ToMonth = 3, ToDay = 30 }, new TariffPeriodConfiguration { FromMonth = 3, FromDay = 31, ToMonth = 5 }));
        await host.ClickAsync("energy-part-toggle");

        // Act: the first one now reaches into the second one, which is closed.
        await host.TypeAsync(EditSection.Prices, "ToDay", "31");
        await host.ClickAsync("energy-edit-problem", index: 1);

        // Assert
        Assert.Equal([Opened, Opened, Closed], GetStates(host));
        Assert.Equal(host.FindInput(EditSection.Prices, "FromDay", index: 1).Id, host.FocusedFields.Last());
    }

    [Fact]
    public async Task WhenAClosedPeriodIsRemoved_ThenItDoesNotHaveToBeOpened()
    {
        // Arrange
        await using var host = new EditorTestHost(CreateInstallation(CreatePeriod(1, 3), CreatePeriod(4, 5)));
        await host.ClickAsync("energy-edit-tab-prices");
        var remove = host.Editor.Find("[data-testid=energy-period] [data-testid=energy-remove]");
        var isReachable = remove.Closest("[hidden]") is null && remove.Closest("button[data-testid=energy-part-toggle]") is null;

        // Act
        await remove.ClickAsync();

        // Assert
        Assert.True(isReachable);
        Assert.Equal([Closed, Closed], GetStates(host));
        Assert.Equal("1 Apr to 31 May", GetReferenced(host, GetToggles(host)[0], "aria-labelledby").Text());
    }

    [Fact]
    public async Task WhenSomethingIsRemoved_ThenTheNextOneOrTheButtonThatAddsOneGetsTheFocus()
    {
        // Arrange
        var installation = CreateInstallation(CreatePeriod(1, 3, CreateWindow(22, 6, 0.2m), CreateWindow(6, 8, 0.3m)), CreatePeriod(4, 5));
        installation.Manager.Circuits = new Dictionary<string, CircuitConfiguration> { ["Garage"] = new(), ["Carport"] = new() };
        await using var host = new EditorTestHost(installation);
        var second = GetToggles(host)[1].Id;

        // Act & Assert: the times of the first period.
        await host.ClickAsync("energy-remove-time");
        Assert.Equal(host.FindInput(EditSection.Prices, "From").Id, host.FocusedFields.Last());
        await host.ClickAsync("energy-remove-time");
        Assert.Equal(host.Editor.FindAllById("energy-add-time")[0].Id, host.FocusedFields.Last());

        // Act & Assert: the periods, after which comes the rest of the year.
        await RemoveAsync("energy-period");
        Assert.Equal(second, host.FocusedFields.Last());
        await RemoveAsync("energy-period");
        Assert.Equal(host.Editor.FindAllById("energy-add-period")[0].Id, host.FocusedFields.Last());

        // Act & Assert: everything else with a bin.
        await RemoveAsync("energy-cable");
        Assert.Equal(host.FindInput(EditSection.Cables, "Name").Id, host.FocusedFields.Last());
        await RemoveAsync("energy-cable");
        Assert.Equal(host.Editor.FindAllById("energy-add-cable")[0].Id, host.FocusedFields.Last());
        await RemoveAsync("energy-battery");
        Assert.Equal(host.Editor.FindAllById("energy-add-battery")[0].Id, host.FocusedFields.Last());
        await RemoveAsync("energy-meter");
        Assert.Equal(host.Editor.FindAllById("energy-add-solar")[0].Id, host.FocusedFields.Last());
        await host.ClickAsync("energy-remove-wallbox");
        Assert.Equal(host.Editor.FindAllById("energy-add-wallbox")[0].Id, host.FocusedFields.Last());
        Assert.DoesNotContain(null, host.FocusedFields);

        Task RemoveAsync(string item) => host.Editor.Find($"[data-testid={item}] [data-testid=energy-remove]").ClickAsync();
    }

    [Theory]
    [InlineData(TariffDays.Weekday, null, 0.2, "Mon to Fri, other prices on weekends")]
    [InlineData(TariffDays.Weekday | TariffDays.Saturday, null, 0.2, "Mon to Fri, other prices on Sundays and holidays")]
    [InlineData(TariffDays.Weekday | TariffDays.SundayAndHoliday, null, 0.2, "Mon to Fri, other prices on Saturdays")]
    [InlineData(TariffDays.Saturday, TariffDays.SundayAndHoliday, 0.2, "Mon to Fri, other prices on weekends")]
    [InlineData(TariffDays.Weekday, null, 0.3, null)]
    [InlineData(TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday, null, 0.2, null)]
    public async Task WhenOtherDaysHaveOtherPrices_ThenTheLineSaysWhich(TariffDays days, TariffDays? otherDays, double price, string? expected)
    {
        // Arrange: the same price as at every other time makes no difference.
        TariffWindowConfiguration[] windows =
        [
            CreateWindow(22, 6, (decimal)price, days),
            .. otherDays is { } other ? new[] { CreateWindow(8, 9, 0.1m, other) } : []
        ];
        await using var host = new EditorTestHost(CreateInstallation(CreatePeriod(1, 3, windows)));

        // Act
        var text = host.Editor.FindAll("[data-testid=energy-period] [data-testid=energy-part-other-days]").Select(element => element.Text()).SingleOrDefault();

        // Assert
        Assert.Equal(expected, text);
    }

    [Fact]
    public async Task WhenThePeriodsCoverTheWholeYear_ThenTheLineOfTheRestShowsNoPrices()
    {
        // Act
        await using var host = new EditorTestHost(CreateInstallation(CreatePeriod(1, 12)));

        // Assert
        Assert.Equal([Closed, Closed], GetStates(host));
        Assert.Empty(host.Editor.FindAll("[data-testid=energy-rest-of-year] [data-testid=energy-part-prices]"));
    }

    private static TestInstallation CreateInstallation(params TariffPeriodConfiguration[] periods)
    {
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Periods = periods;
        return installation;
    }

    private static TariffPeriodConfiguration CreatePeriod(int fromMonth, int toMonth, params TariffWindowConfiguration[] windows) =>
        new() { FromMonth = fromMonth, ToMonth = toMonth, Windows = windows };

    private static TariffWindowConfiguration CreateWindow(
        int from, int to, decimal? price, TariffDays days = TariffDays.Weekday | TariffDays.Saturday | TariffDays.SundayAndHoliday) =>
        new() { From = new TimeOnly(from, 0), To = new TimeOnly(to, 0), ImportPrice = price, Days = days };

    private static IReadOnlyList<IElement> GetToggles(EditorTestHost host) => host.Editor.FindAllById("energy-part-toggle");

    private static string[] GetStates(EditorTestHost host) =>
    [
        .. GetToggles(host).Select(toggle =>
        {
            var isOpen = toggle.GetAttribute("aria-expanded") == "true";
            Assert.Equal(isOpen, !GetReferenced(host, toggle, "aria-controls").HasAttribute("hidden"));
            return isOpen ? Opened : Closed;
        })
    ];

    private static string[] GetActions(EditorTestHost host) => [.. host.Editor.FindAllById("energy-part-action").Select(action => action.Text())];

    private static IElement GetReferenced(EditorTestHost host, IElement element, string attribute) => host.Editor.Find($"[id='{element.GetAttribute(attribute)}']");
}
