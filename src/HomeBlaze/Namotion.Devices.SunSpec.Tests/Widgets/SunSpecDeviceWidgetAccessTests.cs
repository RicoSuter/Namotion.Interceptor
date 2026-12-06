using Bunit;
using HomeBlaze.Abstractions.Sensors;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.SunSpec.HomeBlaze;
using Namotion.Devices.SunSpec.Models;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.SunSpec.Tests.Widgets;

/// <summary>
/// The widget leaves out the subjects below the device that the viewer may not see.
/// </summary>
public sealed class SunSpecDeviceWidgetAccessTests : WidgetAccessTestBase
{
    public SunSpecDeviceWidgetAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static string[] GetValues(IRenderedComponent<SunSpecDeviceWidget> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenTheModelOfALogicalDeviceIsHidden_ThenTheWidgetDoesNotShowItsValue()
    {
        // Arrange
        var device = Attach(new SunSpecDevice(NullLogger<SunSpecDevice>.Instance));
        var meter = new SunSpecAcMeter(203, 40188, 105) { W = 4321m };
        var logicalDevice = new SunSpecLogicalDevice(1, 0) { Models = [meter] };
        device.Units = new Dictionary<int, SunSpecUnit> { [1] = new(1) { Devices = [logicalDevice] } };
        var shownMarkup = Render<SunSpecDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device)).Markup;
        Permissions.NotVisible.Add(meter);

        // Act
        var rendered = Render<SunSpecDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.Contains("4321", shownMarkup, StringComparison.Ordinal);
        Assert.Contains(logicalDevice.Title, rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("4321", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOutOrShowsThemAsMissing()
    {
        // Arrange
        var device = Attach(new SunSpecDevice(NullLogger<SunSpecDevice>.Instance));
        var meter = new SunSpecAcMeter(203, 40188, 105) { W = 4321m };
        device.Units = new Dictionary<int, SunSpecUnit> { [1] = new(1) { Devices = [new SunSpecLogicalDevice(1, 0) { Models = [meter] }] } };
        var shownMarkup = Render<SunSpecDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device)).Markup;
        Permissions.CannotRead.Add(Member(meter, nameof(IPowerMeter.MeasuredPower)));
        Permissions.CannotRead.Add(Member(device, nameof(SunSpecDevice.IsConnected)));

        // Act
        var rendered = Render<SunSpecDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.Contains("4321", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Disconnected", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("4321", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("onnected", rendered.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(nameof(SunSpecDevice.Units))]
    [InlineData(nameof(SunSpecUnit.Devices))]
    public void WhenThePropertyThatHoldsTheLogicalDevicesIsNotReadable_ThenTheWidgetListsNone(string propertyName)
    {
        // Arrange
        var device = Attach(new SunSpecDevice(NullLogger<SunSpecDevice>.Instance));
        var logicalDevice = new SunSpecLogicalDevice(1, 0) { Models = [new SunSpecAcMeter(203, 40188, 105) { W = 4321m }] };
        var unit = new SunSpecUnit(1) { Devices = [logicalDevice] };
        device.Units = new Dictionary<int, SunSpecUnit> { [1] = unit };
        Permissions.CannotRead.Add(propertyName == nameof(SunSpecDevice.Units) ? Member(device, propertyName) : Member(unit, propertyName));

        // Act
        var rendered = Render<SunSpecDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.DoesNotContain(logicalDevice.Title, rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("4321", rendered.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenALogicalDeviceIsHidden_ThenTheEditComponentDoesNotListIt()
    {
        // Arrange
        var device = Attach(new SunSpecDevice(NullLogger<SunSpecDevice>.Instance));
        var shownDevice = new SunSpecLogicalDevice(1, 0);
        var hiddenDevice = new SunSpecLogicalDevice(1, 1);
        device.Units = new Dictionary<int, SunSpecUnit> { [1] = new(1) { Devices = [shownDevice, hiddenDevice] } };
        Permissions.NotVisible.Add(hiddenDevice);

        // Act
        var rendered = Render<SunSpecDeviceEditComponent>(parameters => parameters.Add(component => component.Subject, device));

        // Assert
        Assert.Contains(shownDevice.Title, rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain(hiddenDevice.Title, rendered.Markup, StringComparison.Ordinal);
    }
}
