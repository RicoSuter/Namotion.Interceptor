using Bunit;
using HomeBlaze.Components.Tests.Access;
using Namotion.Devices.Philips.Hue.HomeBlaze;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Philips.Hue.Tests.Widgets;

/// <summary>
/// The widget leaves out the subjects below the device that the viewer may not see.
/// </summary>
public sealed class HueBridgeWidgetAccessTests : WidgetAccessTestBase
{
    public HueBridgeWidgetAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static string[] GetValues(IRenderedComponent<HueBridgeWidgetComponent> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenALightIsHidden_ThenTheWidgetDoesNotCountIt()
    {
        // Arrange
        var bridge = Attach(TestHelpers.CreateTestBridge());
        bridge.Lights = new Dictionary<string, HueLightbulb>
        {
            ["shown"] = TestHelpers.CreateLightbulb("LCT001", isOn: true),
            ["hidden"] = TestHelpers.CreateLightbulb("LCT001", isOn: false)
        };
        Permissions.CannotShow.Add(bridge.Lights["hidden"]);

        // Act
        var rendered = Render<HueBridgeWidgetComponent>(parameters => parameters.Add(widget => widget.Subject, bridge));

        // Assert
        Assert.Equal(["1", "0", "0", "0"], GetValues(rendered));
    }

    [Fact]
    public void WhenALightIsHidden_ThenTheEditComponentDoesNotCountIt()
    {
        // Arrange
        var bridge = Attach(TestHelpers.CreateTestBridge());
        bridge.Lights = new Dictionary<string, HueLightbulb>
        {
            ["shown"] = TestHelpers.CreateLightbulb("LCT001", isOn: true),
            ["hidden"] = TestHelpers.CreateLightbulb("LCT001", isOn: false)
        };
        Permissions.CannotShow.Add(bridge.Lights["hidden"]);

        // Act
        var rendered = Render<HueBridgeEditComponent>(parameters => parameters.Add(component => component.Subject, bridge));

        // Assert
        Assert.Contains("Lights: 1", rendered.Markup, StringComparison.Ordinal);
    }
}
