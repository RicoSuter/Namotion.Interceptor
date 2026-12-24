using Bunit;
using HomeBlaze.Energy.Blazor.Addresses;
using HomeBlaze.Energy.Blazor.Tests.Testing;

namespace HomeBlaze.Energy.Blazor.Tests.Addresses;

public class PageAddressTests
{
    private const string Page = "http://localhost/pages/Energy";

    [Theory]
    [InlineData("", null)]
    [InlineData("?tab=day&day=2026-12-15", "2026-12-15")]
    [InlineData("?tab=day&day=15.12.2026", null)]
    [InlineData("?tab=day&day=2026-02-30", null)]
    [InlineData("?tab=day&day=", null)]
    public void WhenAnAddressHasADay_ThenOnlyAValidOneCounts(string query, string? expected)
    {
        // Act & Assert
        Assert.Equal(expected, PageAddress.Read(Page + query).Day?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("?wallbox=Left&since=20261215T081500Z", true)]
    [InlineData("?wallbox=Left&since=today", false)]
    [InlineData("?wallbox=Left", false)]
    [InlineData("?since=20261215T081500Z", false)]
    public void WhenAnAddressHasACharge_ThenItNeedsItsWallboxAndItsTime(string query, bool isValid)
    {
        // Act & Assert
        Assert.Equal(
            isValid ? ("Left", new DateTimeOffset(2026, 12, 15, 8, 15, 0, TimeSpan.Zero)) : null,
            PageAddress.Read(Page + query).Charge);
    }

    [Fact]
    public async Task WhenAnAddressIsCreated_ThenItIsReadAsTheSame()
    {
        // Arrange
        await using var host = new EnergyPageTestHost(TestResults.Create());
        host.RenderPage();
        var session = TestResults.Session();
        var day = new DateOnly(2026, 5, 19);

        // Act
        host.Navigation.NavigateTo(PageAddress.GetCharges(host.Navigation, showsOnlyLess: true));
        host.Navigation.NavigateTo(PageAddress.GetDay(host.Navigation, day, session));
        var withCharge = PageAddress.Read(host.Navigation.Uri);
        host.Navigation.NavigateTo(PageAddress.GetDay(host.Navigation, day));
        host.Navigation.NavigateTo(PageAddress.GetTab(host.Navigation, PageTab.Check));

        // Assert: another tab keeps what was chosen.
        Assert.Equal(new PageAddress(PageTab.Day, day, (session.LoadId, session.PluggedInAt), ShowsOnlyLess: true), withCharge);
        Assert.Equal(new PageAddress(PageTab.Check, day, Charge: null, ShowsOnlyLess: true), PageAddress.Read(host.Navigation.Uri));
    }
}
