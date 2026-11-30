using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.FritzBox.HomeBlaze;
using Xunit;

namespace Namotion.Devices.FritzBox.Tests.Widgets;

/// <summary>
/// The widgets of the router, an access point and a WLAN show only the values the viewer may read.
/// </summary>
public sealed class FritzBoxWidgetAccessTests : WidgetAccessTestBase
{
    private readonly FritzBox _router = new(NullLogger<FritzBox>.Instance);

    public FritzBoxWidgetAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void WhenMembersOfTheRouterAreNotReadable_ThenTheWidgetLeavesThemOutOrShowsThemAsMissing()
    {
        // Arrange
        Attach(_router);
        _router.HostAddress = "192.0.2.1";
        _router.ExternalIpAddress = "198.51.100.7";
        var shown = Render<FritzBoxWidget>(parameters => parameters.Add(widget => widget.Subject, _router));
        var shownMarkup = shown.Markup;
        Permissions.CannotRead.Add(Member(_router, nameof(FritzBox.IsConnected)));
        Permissions.CannotRead.Add(Member(_router, nameof(FritzBox.ClientCount)));
        Permissions.CannotRead.Add(Member(_router, nameof(FritzBox.ExternalIpAddress)));
        Permissions.CannotRead.Add(Member(_router, nameof(FritzBox.HostAddress)));

        // Act
        var rendered = Render<FritzBoxWidget>(parameters => parameters.Add(widget => widget.Subject, _router));

        // Assert
        Assert.All(
            ["0 / 0", "Disconnected", "198.51.100.7", "https://192.0.2.1"],
            text => Assert.Contains(text, shownMarkup, StringComparison.Ordinal));
        Assert.Contains("0 / —", rendered.Markup, StringComparison.Ordinal);
        Assert.All(
            ["onnected", "198.51.100.7", "192.0.2.1"],
            text => Assert.DoesNotContain(text, rendered.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void WhenMembersOfAnAccessPointAreNotReadable_ThenTheWidgetLeavesThemOut()
    {
        // Arrange
        var accessPoint = Attach(new FritzBoxAccessPoint("AA:BB:CC:DD:EE:01"));
        var shownMarkup = Render<FritzBoxAccessPointWidget>(parameters => parameters.Add(widget => widget.Subject, accessPoint)).Markup;
        Permissions.CannotRead.Add(Member(accessPoint, nameof(FritzBoxAccessPoint.IsConnected)));
        Permissions.CannotRead.Add(Member(accessPoint, nameof(FritzBoxAccessPoint.ClientCount)));

        // Act
        var rendered = Render<FritzBoxAccessPointWidget>(parameters => parameters.Add(widget => widget.Subject, accessPoint));

        // Assert
        Assert.All(["Not in mesh", "Connected clients: 0"], text => Assert.Contains(text, shownMarkup, StringComparison.Ordinal));
        Assert.All(["mesh", "Connected clients"], text => Assert.DoesNotContain(text, rendered.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void WhenTheStateOfTheGuestWlanIsNotReadable_ThenTheWidgetShowsNoSwitchThatLooksOff()
    {
        // Arrange
        var guest = Attach(new FritzBoxGuestWlan(_router, "urn:dslforum-org:service:WLANConfiguration:3"));
        guest.IsOn = true;
        var shown = Render<FritzBoxWlanWidget>(parameters => parameters.Add(widget => widget.Subject, guest));
        var isShownOn = shown.Find("input").HasAttribute("checked");
        Permissions.CannotRead.Add(Member(guest, nameof(FritzBoxWlan.IsOn)));

        // Act
        var rendered = Render<FritzBoxWlanWidget>(parameters => parameters.Add(widget => widget.Subject, guest));

        // Assert
        Assert.True(isShownOn);
        Assert.False(rendered.HasComponent<MudSwitch<bool>>());
        Assert.Equal("Unknown", rendered.Find(".mud-chip").TextContent.Trim());
    }

    [Fact]
    public void WhenWhetherAClientIsWirelessIsNotReadable_ThenTheIconDoesNotTellIt()
    {
        // Arrange
        var client = Attach(new FritzBoxClient(_router, "AA:BB:CC:DD:EE:02"));
        Permissions.CannotRead.Add(Member(client, nameof(FritzBoxClient.IsWireless)));

        // Act
        var rendered = Render<FritzBoxClientWidget>(parameters => parameters.Add(widget => widget.Subject, client));

        // Assert
        Assert.Equal(Icons.Material.Filled.Devices, rendered.FindComponent<MudIcon>().Instance.Icon);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _router.Dispose();
        }

        base.Dispose(disposing);
    }
}
