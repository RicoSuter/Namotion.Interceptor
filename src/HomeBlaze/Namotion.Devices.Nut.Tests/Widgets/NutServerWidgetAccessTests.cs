using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Nut.HomeBlaze;
using Xunit;

namespace Namotion.Devices.Nut.Tests.Widgets;

/// <summary>
/// The widget leaves out the UPS that the viewer may not see and shows the values they may not read as missing.
/// </summary>
public sealed class NutServerWidgetAccessTests : WidgetAccessTestBase
{
    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetShowsThemAsMissing()
    {
        // Arrange
        var server = CreateServer(CreateUps("cyberpower", "Office UPS"));
        server.Name = "Basement server";
        var ups = server.Devices["cyberpower"];
        var shownText = ShownText(Render<NutServerWidget>(parameters => parameters.Add(widget => widget.Subject, server)));
        Permissions.CannotRead.Add(Member(server, nameof(NutServer.IsConnected)));
        Permissions.CannotRead.Add(Member(server, nameof(NutServer.Title)));
        Permissions.CannotRead.Add(Member(ups, nameof(NutUps.Title)));
        Permissions.CannotRead.Add(Member(ups, nameof(NutUps.BatteryLevel)));
        Permissions.CannotRead.Add(Member(ups, nameof(NutUps.RemainingBatteryRuntime)));
        Permissions.CannotRead.Add(Member(ups, nameof(NutUps.Power)));

        // Act
        var renderedText = ShownText(Render<NutServerWidget>(parameters => parameters.Add(widget => widget.Subject, server)));

        // Assert
        Assert.Contains("Connected", shownText, StringComparison.Ordinal);
        Assert.Contains("Office UPS", shownText, StringComparison.Ordinal);
        Assert.Contains("Basement server", shownText, StringComparison.Ordinal);
        Assert.Contains("85", shownText, StringComparison.Ordinal);
        Assert.Contains("1:05:00", shownText, StringComparison.Ordinal);
        Assert.Contains("123 W", shownText, StringComparison.Ordinal);
        Assert.DoesNotContain("onnected", renderedText, StringComparison.Ordinal);
        Assert.DoesNotContain("Office UPS", renderedText, StringComparison.Ordinal);
        Assert.DoesNotContain("Basement server", renderedText, StringComparison.Ordinal);
        Assert.Contains(NutServer.DefaultName, renderedText, StringComparison.Ordinal);
        Assert.DoesNotContain("85", renderedText, StringComparison.Ordinal);
        Assert.DoesNotContain("1:05:00", renderedText, StringComparison.Ordinal);
        Assert.DoesNotContain("123 W", renderedText, StringComparison.Ordinal);
        Assert.Contains("Online", renderedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(nameof(NutUps.IsRunningOnBattery))]
    [InlineData(nameof(NutUps.IsOnline))]
    public void WhenTheStatusIsNotReadable_ThenTheWidgetShowsNoStatus(string propertyName)
    {
        // Arrange
        var server = CreateServer(CreateUps("cyberpower", "Office UPS"));
        server.Devices["cyberpower"].IsOnline = false;
        Permissions.CannotRead.Add(Member(server.Devices["cyberpower"], propertyName));

        // Act
        var rendered = Render<NutServerWidget>(parameters => parameters.Add(widget => widget.Subject, server));

        // Assert
        Assert.Contains("Office UPS", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Offline", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Online", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("On battery", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenAUpsIsNotReadable_ThenTheWidgetLeavesItOut()
    {
        // Arrange
        var server = CreateServer(CreateUps("cyberpower", "Office UPS"), CreateUps("eaton", "Rack UPS"));
        Permissions.NotReadable.Add(server.Devices["eaton"]);

        // Act
        var rendered = Render<NutServerWidget>(parameters => parameters.Add(widget => widget.Subject, server));

        // Assert
        Assert.Contains("Office UPS", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Rack UPS", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheDevicesAreNotReadable_ThenTheWidgetListsNoUps()
    {
        // Arrange
        var server = CreateServer(CreateUps("cyberpower", "Office UPS"));
        Permissions.CannotRead.Add(Member(server, nameof(NutServer.Devices)));

        // Act
        var rendered = Render<NutServerWidget>(parameters => parameters.Add(widget => widget.Subject, server));

        // Assert
        Assert.DoesNotContain("Office UPS", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Battery", rendered.Markup, StringComparison.Ordinal);
    }

    // MudBlazor writes random GUIDs into element ids, so a digit pair can appear in the markup by chance.
    private static string ShownText(IRenderedComponent<NutServerWidget> rendered) =>
        string.Concat(rendered.Nodes.Select(node => node.TextContent));

    private static NutServer CreateServer(params NutUps[] upsList)
    {
        var server = Attach(new NutServer(NullLogger<NutServer>.Instance));
        server.IsConnected = true;
        server.Devices = upsList.ToDictionary(ups => ups.Name, StringComparer.Ordinal);
        return server;
    }

    private static NutUps CreateUps(string name, string description) =>
        new(name)
        {
            Description = description,
            BatteryLevel = 0.85m,
            RemainingBatteryRuntime = TimeSpan.FromMinutes(65),
            Power = 123m,
            IsRunningOnBattery = false,
            IsOnline = true
        };
}
