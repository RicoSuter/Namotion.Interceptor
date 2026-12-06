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
        Permissions.NotVisible.Add(bridge.Lights["hidden"]);

        // Act
        var rendered = Render<HueBridgeWidgetComponent>(parameters => parameters.Add(widget => widget.Subject, bridge));

        // Assert
        Assert.Equal(["1", "0", "0", "0"], GetValues(rendered));
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOut()
    {
        // Arrange
        var bridge = Attach(TestHelpers.CreateTestBridge());
        bridge.IsConnected = true;
        var shown = Render<HueBridgeWidgetComponent>(parameters => parameters.Add(widget => widget.Subject, bridge));
        var shownValues = GetValues(shown);
        Permissions.CannotRead.Add(Member(bridge, nameof(HueBridge.Lights)));
        Permissions.CannotRead.Add(Member(bridge, nameof(HueBridge.MotionSensors)));
        Permissions.CannotRead.Add(Member(bridge, nameof(HueBridge.ButtonDevices)));
        Permissions.CannotRead.Add(Member(bridge, nameof(HueBridge.IsConnected)));
        Permissions.CannotRead.Add(Member(bridge, nameof(HueBridge.Power)));

        // Act
        var rendered = Render<HueBridgeWidgetComponent>(parameters => parameters.Add(widget => widget.Subject, bridge));

        // Assert
        Assert.Equal(5, shownValues.Length);
        Assert.Equal(["0", "0"], GetValues(rendered));
        Assert.DoesNotContain("Lights", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("Sensors", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("onnected", rendered.Markup, StringComparison.Ordinal);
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
        Permissions.NotVisible.Add(bridge.Lights["hidden"]);

        // Act
        var rendered = Render<HueBridgeEditComponent>(parameters => parameters.Add(component => component.Subject, bridge));

        // Assert
        Assert.Contains("Lights: 1", rendered.Markup, StringComparison.Ordinal);
    }
}
