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
        Permissions.CannotShow.Add(device.Switches[1]);
        Permissions.CannotShow.Add(device.Covers[0]);
        Permissions.CannotShow.Add(device.Inputs[0]);
        Permissions.CannotShow.Add(device.EnergyMeter);

        // Act
        var rendered = Render<ShellyDeviceWidget>(parameters => parameters.Add(widget => widget.Subject, device));

        // Assert
        Assert.Contains("4321", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("4321", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(["1", "1"], GetValues(rendered));
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
