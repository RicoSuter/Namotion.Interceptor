using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Wallbox.HomeBlaze;
using Namotion.Devices.Wallbox.Model;
using Xunit;

namespace Namotion.Devices.Wallbox.Tests.Widgets;

/// <summary>
/// The widget shows only the values the viewer may read.
/// </summary>
public sealed class WallboxChargerWidgetAccessTests : WidgetAccessTestBase
{
    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOutOrShowsThemAsMissing()
    {
        // Arrange
        var charger = Attach(new WallboxCharger(new TestHttpClientFactory(), NullLogger<WallboxCharger>.Instance));
        charger.ChargerStatus = WallboxChargerStatus.Ready;
        charger.ChargingPower = 7400m;
        charger.IsLocked = true;
        var shownMarkup = Render<WallboxChargerWidget>(parameters => parameters.Add(widget => widget.Subject, charger)).Markup;
        Permissions.CannotRead.Add(Member(charger, nameof(WallboxCharger.ChargerStatus)));
        Permissions.CannotRead.Add(Member(charger, nameof(WallboxCharger.ChargingPower)));
        Permissions.CannotRead.Add(Member(charger, nameof(WallboxCharger.IsLocked)));
        Permissions.CannotRead.Add(Member(charger, nameof(WallboxCharger.IsConnected)));

        // Act
        var rendered = Render<WallboxChargerWidget>(parameters => parameters.Add(widget => widget.Subject, charger));

        // Assert
        Assert.All(["Ready", "kW", "Locked", "Disconnected"], text => Assert.Contains(text, shownMarkup, StringComparison.Ordinal));
        Assert.All(["Ready", "Status", "kW", "Locked", "onnected"], text => Assert.DoesNotContain(text, rendered.Markup, StringComparison.Ordinal));
        Assert.Equal("—", rendered.FindAll(".mud-typography-h6")[^1].TextContent.Trim());
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
