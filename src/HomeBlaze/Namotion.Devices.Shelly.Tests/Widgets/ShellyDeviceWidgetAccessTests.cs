using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Shelly.HomeBlaze;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Shelly.Tests.Widgets;

/// <summary>
/// The widget leaves out the subjects below the device that the viewer may not see.
/// </summary>
public sealed class ShellyDeviceWidgetAccessTests : WidgetAccessTestBase
{
    private static string[] GetValues(IRenderedComponent<ShellyDeviceWidget> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenTheComponentsOfTheDeviceAreHidden_ThenTheWidgetNeitherCountsNorReadsThem()
    {
        // Arrange
        var device = Attach(new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance));
        device.Switches = [new ShellySwitch(device, 0), new ShellySwitch(device, 1)];
        device.Covers = [new ShellyCover(device, 0)];
        device.Inputs = [new ShellyInput(0), new ShellyInput(1)];
        device.EnergyMeter = new ShellyEnergyMeter { MeasuredPower = 4321m };
        var shownMarkup = Render<ShellyDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device)).Markup;
        Permissions.NotVisible.Add(device.Switches[1]);
        Permissions.NotVisible.Add(device.Covers[0]);
        Permissions.NotVisible.Add(device.Inputs[0]);
        Permissions.NotVisible.Add(device.EnergyMeter);

        // Act
        var rendered = Render<ShellyDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.Contains("4321", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("4321", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(["1", "1"], GetValues(rendered));
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOutOrShowsThemAsMissing()
    {
        // Arrange
        var device = Attach(new ShellyDevice(new TestHttpClientFactory(), NullLogger<ShellyDevice>.Instance) { HostAddress = "192.0.2.8" });
        device.Switches = [new ShellySwitch(device, 0)];
        device.EnergyMeter = new ShellyEnergyMeter { MeasuredPower = 4321m };
        var shownMarkup = Render<ShellyDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device)).Markup;
        Permissions.CannotRead.Add(Member(device, nameof(ShellyDevice.Title)));
        Permissions.CannotRead.Add(Member(device, nameof(ShellyDevice.HostAddress)));
        Permissions.CannotRead.Add(Member(device, nameof(ShellyDevice.IsConnected)));
        Permissions.CannotRead.Add(Member(device.EnergyMeter, nameof(ShellyEnergyMeter.MeasuredPower)));

        // Act
        var rendered = Render<ShellyDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.Contains("192.0.2.8", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Disconnected", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.8", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("onnected", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(["1", "\u2014 W"], GetValues(rendered));
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
