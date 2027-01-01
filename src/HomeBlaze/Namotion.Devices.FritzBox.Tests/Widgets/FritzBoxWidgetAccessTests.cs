using Bunit;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Operations;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.FritzBox.HomeBlaze;
using Namotion.Devices.FritzBox.Parsing;
using Xunit;

namespace Namotion.Devices.FritzBox.Tests.Widgets;

/// <summary>
/// The widgets of the router, an access point, a WLAN and a client show only the values the viewer may read.
/// </summary>
public sealed class FritzBoxWidgetAccessTests : WidgetAccessTestBase
{
    public FritzBoxWidgetAccessTests()
    {
        Services.AddScoped<ISubjectOperationService, SubjectOperationService>();
    }

    private readonly FritzBox _router = new(NullLogger<FritzBox>.Instance);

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
        Permissions.CannotRead.Add(Member(_router, nameof(FritzBox.Clients)));
        Permissions.CannotRead.Add(Member(_router, nameof(FritzBox.ExternalIpAddress)));
        Permissions.CannotRead.Add(Member(_router, nameof(FritzBox.HostAddress)));

        // Act
        var rendered = Render<FritzBoxWidget>(parameters => parameters.Add(widget => widget.Subject, _router));

        // Assert
        Assert.All(
            ["0 / 0", "Disconnected", "198.51.100.7", "https://192.0.2.1"],
            text => Assert.Contains(text, shownMarkup, StringComparison.Ordinal));
        Assert.Contains("— / —", rendered.Markup, StringComparison.Ordinal);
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
        Permissions.CannotRead.Add(Member(accessPoint, nameof(FritzBoxAccessPoint.Clients)));

        // Act
        var rendered = Render<FritzBoxAccessPointWidget>(parameters => parameters.Add(widget => widget.Subject, accessPoint));

        // Assert
        Assert.All(["Not in mesh", "Connected clients: 0"], text => Assert.Contains(text, shownMarkup, StringComparison.Ordinal));
        Assert.All(["mesh", "Connected clients"], text => Assert.DoesNotContain(text, rendered.Markup, StringComparison.Ordinal));
    }

    [Fact]
    public void WhenClientsAreHidden_ThenTheRouterAndAccessPointWidgetsDoNotCountThem()
    {
        // Arrange
        Attach(_router);
        var accessPoint = new FritzBoxAccessPoint("AA:BB:CC:DD:EE:01");
        _router.Clients = new Dictionary<string, FritzBoxClient>(StringComparer.Ordinal)
        {
            ["present"] = new(_router, "02:00:00:00:01:01") { IsPresent = true },
            ["absent"] = new(_router, "02:00:00:00:01:02") { IsPresent = false },
            ["unreadable"] = new(_router, "02:00:00:00:01:03") { IsPresent = true },
            ["hidden"] = new(_router, "02:00:00:00:01:04") { IsPresent = true }
        };
        _router.AccessPoints = new Dictionary<string, FritzBoxAccessPoint>(StringComparer.Ordinal) { ["ap"] = accessPoint };
        accessPoint.Clients = new Dictionary<string, FritzBoxClient>(StringComparer.Ordinal)
        {
            ["present"] = _router.Clients["present"],
            ["hidden"] = _router.Clients["hidden"]
        };
        Permissions.NotReadable.Add(_router.Clients["hidden"]);
        Permissions.CannotRead.Add(Member(_router.Clients["unreadable"], nameof(FritzBoxClient.IsPresent)));

        // Act
        var router = Render<FritzBoxWidget>(parameters => parameters.Add(widget => widget.Subject, _router));
        var accessPointWidget = Render<FritzBoxAccessPointWidget>(parameters => parameters.Add(widget => widget.Subject, accessPoint));

        // Assert
        Assert.Contains("1 / 3", router.Markup, StringComparison.Ordinal);
        Assert.Contains("Connected clients: 1", accessPointWidget.Markup, StringComparison.Ordinal);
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
    public void WhenValuesOfTheClientAreNotReadable_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        const string macAddress = "AA:BB:CC:DD:EE:01";
        var client = Attach(new FritzBoxClient(_router, macAddress));
        client.Update(new HostEntry(macAddress, "192.168.178.20", true, "laptop", "802.11", 0, 144, false), null, null);
        var shownMarkup = Render<FritzBoxClientWidget>(parameters => parameters.Add(widget => widget.Subject, client)).Markup;
        Permissions.CannotRead.Add(Member(client, nameof(FritzBoxClient.Title)));
        Permissions.CannotRead.Add(Member(client, nameof(FritzBoxClient.IpAddress)));
        Permissions.CannotRead.Add(Member(client, nameof(FritzBoxClient.IsPresent)));

        // Act
        var rendered = Render<FritzBoxClientWidget>(parameters => parameters.Add(widget => widget.Subject, client));

        // Assert
        Assert.Contains("laptop", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("192.168.178.20", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Present", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("laptop", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("192.168.178.20", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Present", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Absent", rendered.Markup, StringComparison.Ordinal);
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
