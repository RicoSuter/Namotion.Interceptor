using Bunit;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Installation.Blazor;
using Xunit;

namespace HomeBlaze.Installation.Tests.Widgets;

/// <summary>
/// The widget shows only the values the viewer may read.
/// </summary>
public sealed class InstallationWidgetAccessTests : WidgetAccessTestBase
{
    private readonly HomeBlazeInstallation _installation;

    public InstallationWidgetAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _installation = Attach(HomeBlazeInstallationTests.CreateInstallation(HomeBlazeInstallationTests.CreateBuild()));
        _installation.UpdateAvailable = true;
        _installation.LatestVersion = "0.6.0";
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOut()
    {
        // Arrange
        var shown = RenderWidget();
        Permissions.CannotRead.Add(Member(_installation, nameof(HomeBlazeInstallation.Version)));
        Permissions.CannotRead.Add(Member(_installation, nameof(HomeBlazeInstallation.VersionUrl)));
        Permissions.CannotRead.Add(Member(_installation, nameof(HomeBlazeInstallation.LatestVersion)));
        Permissions.CannotRead.Add(Member(_installation, nameof(HomeBlazeInstallation.IsDeveloperMode)));

        // Act
        var hidden = RenderWidget();

        // Assert
        Assert.All(["0.5.0", "Update available: 0.6.0", "developer mode off"], text => Assert.Contains(text, shown, StringComparison.Ordinal));
        Assert.All(["0.5.0", "0.6.0", "developer mode"], text => Assert.DoesNotContain(text, hidden, StringComparison.Ordinal));
        Assert.Contains("Update available", hidden, StringComparison.Ordinal);
        Assert.Contains("Production", hidden, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenTheChannelIsNotReadable_ThenTheDetailsOfTheUpdateDoNotTellIt()
    {
        // Arrange
        Permissions.CannotRead.Add(Member(_installation, nameof(HomeBlazeInstallation.Channel)));

        // Act
        var rendered = RenderWidget();

        // Assert
        Assert.Contains("Update available", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("0.6.0", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("installation-widget-channel", rendered, StringComparison.Ordinal);
    }

    private string RenderWidget() =>
        Render<InstallationWidget>(parameters => parameters.Add(widget => widget.Subject, _installation)).Markup;
}
