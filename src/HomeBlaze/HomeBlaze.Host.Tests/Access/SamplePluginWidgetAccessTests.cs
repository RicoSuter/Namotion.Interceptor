using Bunit;
using HomeBlaze.Components.Tests.Access;
using MyCompany.SamplePlugin1;
using MyCompany.SamplePlugin1.HomeBlaze;
using MyCompany.SamplePlugin2;
using MyCompany.SamplePlugin2.HomeBlaze;

namespace HomeBlaze.Host.Tests.Access;

/// <summary>
/// The widgets of the sample plugins, which plugin authors copy, show only the values the viewer may read.
/// </summary>
public sealed class SamplePluginWidgetAccessTests : WidgetAccessTestBase
{
    [Fact]
    public void WhenMembersOfTheFirstDeviceAreNotReadable_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        using var device = Attach(new SampleDevice1 { Name = "Attic sensor" });
        Permissions.CannotRead.Add(Member(device, nameof(SampleDevice1.Name)));
        Permissions.CannotRead.Add(Member(device, nameof(SampleDevice1.Temperature)));

        // Act
        var rendered = Render<SampleDevice1Widget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.DoesNotContain("Attic sensor", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(
            ["— °C", $"{device.Humidity:F1} %"],
            rendered.FindAll(".mud-typography-h5").Take(2).Select(value => value.TextContent.Trim()));
    }

    [Fact]
    public void WhenMembersOfTheSecondDeviceAreNotReadable_ThenTheWidgetDoesNotShowThem()
    {
        // Arrange
        using var device = Attach(new SampleDevice2());
        Member(device, nameof(SampleDevice2.LightLevel)).SetValue(5d);
        var shownMarkup = Render<SampleDevice2Widget>(parameters => parameters.Add(widget => widget.Subject, device)).Markup;
        Permissions.CannotRead.Add(Member(device, nameof(SampleDevice2.LightLevel)));
        Permissions.CannotRead.Add(Member(device, nameof(SampleDevice2.IsDark)));

        // Act
        var rendered = Render<SampleDevice2Widget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.Contains("Low light level detected", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("Low light level detected", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal("— lux", rendered.Find(".mud-typography-h5").TextContent.Trim());
    }
}
