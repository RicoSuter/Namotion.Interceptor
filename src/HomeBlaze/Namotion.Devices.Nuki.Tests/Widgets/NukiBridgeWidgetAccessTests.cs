using Bunit;
using HomeBlaze.Abstractions.Devices.Locks;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.Nuki.HomeBlaze;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Nuki.Tests.Widgets;

/// <summary>
/// The widgets leave out the subjects below the device that the viewer may not see and the values it may not read.
/// </summary>
public sealed class NukiBridgeWidgetAccessTests : WidgetAccessTestBase
{
    public NukiBridgeWidgetAccessTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
    }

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
        Permissions.NotVisible.Add(bridge.Locks["2"]);
        Permissions.NotVisible.Add(bridge.Openers["3"]);

        // Act
        var rendered = Render<NukiBridgeWidget>(parameters => parameters.Add(widget => widget.Subject, bridge));

        // Assert
        Assert.Equal(["1", "0"], GetValues(rendered));
    }

    [Fact]
    public void WhenTheViewerMayNotReadTheLocksOfTheBridge_ThenTheWidgetLeavesTheirCountOut()
    {
        // Arrange
        var bridge = Attach(new NukiBridge(NullLogger<NukiBridge>.Instance));
        bridge.Locks = new Dictionary<string, NukiSmartLock> { ["1"] = new(bridge, 1, NukiDeviceType.SmartLock) };
        bridge.Openers = new Dictionary<string, NukiOpener> { ["3"] = new(bridge, 3) };
        Permissions.CannotRead.Add(Member(bridge, nameof(NukiBridge.Locks)));

        // Act
        var rendered = Render<NukiBridgeWidget>(parameters => parameters.Add(widget => widget.Subject, bridge));

        // Assert
        Assert.Equal(["1"], GetValues(rendered));
    }

    [Fact]
    public void WhenTheConnectionOfTheBridgeIsNotReadable_ThenNeitherTheChipNorTheIconTellsIt()
    {
        // Arrange
        var bridge = Attach(new NukiBridge(NullLogger<NukiBridge>.Instance));
        bridge.IsConnected = true;
        var shown = RenderIcon(bridge);
        Permissions.CannotRead.Add(Member(bridge, nameof(NukiBridge.IsConnected)));

        // Act
        var connected = RenderIcon(bridge);
        bridge.IsConnected = false;
        var disconnected = RenderIcon(bridge);

        // Assert
        Assert.Equal(Color.Success, shown.Color);
        Assert.Equal(connected, disconnected);
        Assert.Equal(Color.Default, connected.Color);
        Assert.False(connected.HasChip);
    }

    [Fact]
    public void WhenTheStateOfALockIsNotReadable_ThenNeitherTheTextNorTheIconTellsIt()
    {
        // Arrange
        var bridge = Attach(new NukiBridge(NullLogger<NukiBridge>.Instance));
        var smartLock = new NukiSmartLock(bridge, 1, NukiDeviceType.SmartLock) { LockState = DoorLockState.Unlocked, BatteryLevel = 0.8m };
        bridge.Locks = new Dictionary<string, NukiSmartLock> { ["1"] = smartLock };
        var shown = Render<NukiSmartLockWidget>(parameters => parameters.Add(widget => widget.Subject, smartLock));
        var shownIcon = shown.FindComponent<MudIcon>().Instance;
        Permissions.CannotRead.Add(Member(smartLock, nameof(NukiSmartLock.LockState)));
        Permissions.CannotRead.Add(Member(smartLock, nameof(NukiSmartLock.BatteryLevel)));

        // Act
        var rendered = Render<NukiSmartLockWidget>(parameters => parameters.Add(widget => widget.Subject, smartLock));

        // Assert
        var icon = rendered.FindComponent<MudIcon>().Instance;
        Assert.Equal((Icons.Material.Filled.LockOpen, Color.Warning), (shownIcon.Icon, shownIcon.Color));
        Assert.Equal((Icons.Material.Filled.DoorFront, Color.Default), (icon.Icon, icon.Color));
        Assert.Equal("Unknown", rendered.Find(".mud-chip").TextContent.Trim());
        Assert.DoesNotContain("80", rendered.Find(".mud-paper").TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void WhenWhetherAnOpenerRingsIsNotReadable_ThenTheWidgetDoesNotTellIt()
    {
        // Arrange
        var bridge = Attach(new NukiBridge(NullLogger<NukiBridge>.Instance));
        var opener = new NukiOpener(bridge, 3) { IsRinging = true, LastRingTime = DateTimeOffset.UnixEpoch };
        bridge.Openers = new Dictionary<string, NukiOpener> { ["3"] = opener };
        var shownMarkup = Render<NukiOpenerWidget>(parameters => parameters.Add(widget => widget.Subject, opener)).Markup;
        Permissions.CannotRead.Add(Member(opener, nameof(NukiOpener.IsRinging)));

        // Act
        var rendered = Render<NukiOpenerWidget>(parameters => parameters.Add(widget => widget.Subject, opener));

        // Assert
        var icon = rendered.FindComponent<MudIcon>().Instance;
        Assert.Contains("Ringing, since", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("Ringing", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal((Icons.Material.Filled.Notifications, Color.Default), (icon.Icon, icon.Color));
    }

    private (string? Icon, Color Color, bool HasChip) RenderIcon(NukiBridge bridge)
    {
        var rendered = Render<NukiBridgeWidget>(parameters => parameters.Add(widget => widget.Subject, bridge));
        var icon = rendered.FindComponent<MudIcon>().Instance;
        return (icon.Icon, icon.Color, rendered.HasComponent<MudChip<string>>());
    }
}
