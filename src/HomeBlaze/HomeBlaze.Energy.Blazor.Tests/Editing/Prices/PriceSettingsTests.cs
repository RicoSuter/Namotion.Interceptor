using Bunit;
using HomeBlaze.Energy.Blazor.Editing;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Prices;

/// <summary>The section "Your prices" of the dialog.</summary>
public class PriceSettingsTests
{
    [Theory]
    [InlineData("en-US", "$ per kWh")]
    [InlineData("de-CH", "CHF per kWh")]
    [InlineData("", "per kWh")]
    public async Task WhenAPriceIsEntered_ThenItsCurrencyIsNextToIt(string culture, string unit)
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();

        // Act
        await using var host = new EditorTestHost(installation, culture);

        // Assert
        Assert.Equal([unit, unit], GetPriceUnits(host));
    }

    [Fact]
    public async Task WhenTheEnergyManagerIsNew_ThenTheCurrencyOfTheComputerIsFilledInAndCanBeChanged()
    {
        // Arrange
        await using var host = new EditorTestHost(new TestInstallation(), "de-DE");
        var (shown, isSuggested) = (host.FindInput(EditSection.Prices, "Currency").GetAttribute("value"), IsCurrencySuggested());

        // Act
        await host.TypeAsync(EditSection.Prices, "Currency", "chf ");

        // Assert
        Assert.Equal(("EUR", true, false), (shown, isSuggested, IsCurrencySuggested()));
        Assert.Equal(["CHF per kWh", "CHF per kWh"], GetPriceUnits(host));

        bool IsCurrencySuggested() => host.Editor.FindAll("[data-testid=energy-edit-prices] [data-testid=energy-suggestion]").Count == 1;
    }

    [Fact]
    public async Task WhenTheFileHasNoCurrency_ThenItStaysThatWayAndTheDialogShowsWhatApplies()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation, "de-DE");
        var input = host.FindInput(EditSection.Prices, "Currency");
        var (value, placeholder) = (input.GetAttribute("value"), input.GetAttribute("placeholder"));

        // Act
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0,35");
        await host.SaveAsync();

        // Assert
        Assert.Equal((null, "EUR"), (value, placeholder));
        Assert.Contains("Its three letters, such as EUR, CHF or USD. Empty: EUR, from the language of the computer.", host.GetHelpTexts());
        Assert.Equal((null, 0.35m), (installation.Manager.Tariff.Currency, installation.Manager.Tariff.ImportPrice));
    }

    [Fact]
    public async Task WhenTheCurrencyIsNotKnown_ThenTheDialogAsksForItButCanBeSavedWithoutIt()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation, culture: "");
        var (isValid, texts) = (host.Editor.Instance.IsValid, host.GetHelpTexts());

        // Act
        await host.TypeAsync(EditSection.Prices, "Currency", "NOK");
        await host.SaveAsync();

        // Assert
        const string question = "Please enter it. Without it, amounts are shown as plain numbers. Its three letters, such as EUR, CHF or USD.";
        Assert.True(isValid);
        Assert.Contains(question, texts);
        Assert.DoesNotContain(question, host.GetHelpTexts());
        Assert.Equal(["NOK per kWh", "NOK per kWh"], GetPriceUnits(host));
        Assert.Equal("NOK", installation.Manager.Tariff.Currency);
    }

    [Theory]
    [InlineData("From", "09:15 to 15:30", "Winter, 06:15 to 15:30: from")]
    [InlineData("To", "06:15 to 09:15", "Winter, 06:15 to 15:30: to")]
    public async Task WhenATimeIsNotComplete_ThenItBlocksSavingUntilItIs(string setting, string expected, string label)
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        installation.Manager.Tariff.Periods =
            [new TariffPeriodConfiguration { Name = "Winter", Windows = [new TariffWindowConfiguration { From = new TimeOnly(6, 15), To = new TimeOnly(15, 30), ImportPrice = 0.2m }] }];
        await using var host = new EditorTestHost(installation);

        // Act: the browser gives no text as long as a part of the time is missing.
        await host.TypeAsync(EditSection.Prices, setting, string.Empty);
        var (isValid, problems, state) = (host.Editor.Instance.IsValid, host.GetProblems(), host.Editor.Text("energy-edit-tab-prices"));
        await host.TypeAsync(EditSection.Prices, setting, "09:15");
        await host.SaveAsync();

        // Assert
        Assert.False(isValid);
        Assert.Equal([label], problems);
        Assert.Contains("has a mistake", state, StringComparison.Ordinal);
        var window = installation.Manager.Tariff.Periods[0].Windows[0];
        Assert.Equal(expected, $"{window.From:HH:mm} to {window.To:HH:mm}");
    }

    [Fact]
    public async Task WhenAFileHasADateTwice_ThenTheDialogOpens()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        var christmas = new DateOnly(2026, 12, 25);
        (installation.Manager.Tariff.Holidays, installation.Manager.Tariff.Periods) = ([christmas, christmas], [new TariffPeriodConfiguration()]);

        // Act
        await using var host = new EditorTestHost(installation);

        // Assert
        Assert.Equal("Fri 25 Dec 2026", Assert.Single(host.Editor.FindAllById("energy-holiday")).Text());
    }

    [Fact]
    public async Task WhenATimeWithAnotherPriceIsAdded_ThenItGetsTheFocus()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        await host.ClickAsync("energy-add-time");
        var first = host.FindInput(EditSection.Prices, "From").Id;
        await host.ClickAsync("energy-add-time");
        var second = host.FindInput(EditSection.Prices, "From", index: 1).Id;

        // Assert
        Assert.Equal([first, second], host.FocusedFields);
    }

    [Fact]
    public async Task WhenANumberIsTypedCharacterByCharacter_ThenTheTextStaysAsItIsTyped()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);
        var shown = new List<string?>();

        // Act
        foreach (var text in new[] { "0", "0.", "0.2", "0.20" })
        {
            await host.TypeAsync(EditSection.Prices, "ImportPrice", text);
            shown.Add(host.FindInput(EditSection.Prices, "ImportPrice").GetAttribute("value"));
        }

        // Assert
        Assert.Equal(["0", "0.", "0.2", "0.20"], shown);
        Assert.True(host.Editor.Instance.IsValid);
    }

    [Fact]
    public async Task WhenNightPricesOverlap_ThenTheWeekShowsTheMistake()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act
        await host.ClickAsync("energy-add-time");
        await host.TypeAsync(EditSection.Prices, "ImportPrice", "0.2", index: 1);
        var week = host.Editor.FindAll("[data-testid=energy-week] .energy-week-bar")[0].GetAttribute("aria-label");
        await host.ClickAsync("energy-fill-gaps");
        await host.TypeAsync(EditSection.Prices, "From", "20:00");

        // Assert
        Assert.Equal("Mon to Fri. 00:00 to 06:00: 0.20; 06:00 to 22:00: 0.30, the price at every other time; 22:00 to 24:00: 0.20", week);
        Assert.Equal("Red: two prices apply at the same time.", host.Editor.Text("energy-week-mistake"));
        Assert.False(host.Editor.Instance.IsValid);
    }

    private static string[] GetPriceUnits(EditorTestHost host) =>
        [.. host.Editor.FindAll("[data-testid=energy-edit-prices] .mud-input-adornment").Select(adornment => adornment.Text())];
}
