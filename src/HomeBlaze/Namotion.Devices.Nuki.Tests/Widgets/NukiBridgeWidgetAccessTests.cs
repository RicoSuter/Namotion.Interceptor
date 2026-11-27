using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Nuki.HomeBlaze;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Xunit;

namespace Namotion.Devices.Nuki.Tests.Widgets;

/// <summary>
/// The widget leaves out the subjects below the device that the viewer may not see.
/// </summary>
public sealed class NukiBridgeWidgetAccessTests : WidgetAccessTestBase
{
    private static string[] GetValues(IRenderedComponent<NukiBridgeWidget> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenALockAndAnOpenerAreHidden_ThenTheWidgetDoesNotCountThem()
    {
        // Arrange
        var bridge = Attach(new NukiBridge(NullLogger<NukiBridge>.Instance));
        bridge.Locks = new Dictionary<string, NukiSmartLock>
        {
            ["1"] = new(bridge, 1, NukiDeviceType.SmartLock),
            ["2"] = new(bridge, 2, NukiDeviceType.SmartLock)
        };
        bridge.Openers = new Dictionary<string, NukiOpener> { ["3"] = new(bridge, 3) };
        Permissions.CannotShow.Add(bridge.Locks["2"]);
        Permissions.CannotShow.Add(bridge.Openers["3"]);

        // Act
        var rendered = Render<NukiBridgeWidget>(parameters => parameters.Add(widget => widget.Subject, bridge));

        // Assert
        Assert.Equal(["1", "0"], GetValues(rendered));
    }

    [Fact]
    public void WhenTheViewerMayNotReadTheLocksOfTheBridge_ThenTheWidgetCountsNone()
    {
        // Arrange
        var bridge = Attach(new NukiBridge(NullLogger<NukiBridge>.Instance));
        bridge.Locks = new Dictionary<string, NukiSmartLock> { ["1"] = new(bridge, 1, NukiDeviceType.SmartLock) };
        bridge.Openers = new Dictionary<string, NukiOpener> { ["3"] = new(bridge, 3) };
        Permissions.CannotRead.Add(bridge.TryGetRegisteredSubject()!.TryGetProperty(nameof(NukiBridge.Locks))!);

        // Act
        var rendered = Render<NukiBridgeWidget>(parameters => parameters.Add(widget => widget.Subject, bridge));

        // Assert
        Assert.Equal(["0", "1"], GetValues(rendered));
    }
}
