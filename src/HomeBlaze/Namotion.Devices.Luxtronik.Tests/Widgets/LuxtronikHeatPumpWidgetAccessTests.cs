using Bunit;
using HomeBlaze.Abstractions;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using Namotion.Devices.Luxtronik.Enums;
using Namotion.Devices.Luxtronik.HomeBlaze;
using Namotion.Devices.Luxtronik.Model;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Luxtronik.Tests.Widgets;

/// <summary>
/// The widget leaves out the subjects below the device that the viewer may not see.
/// </summary>
public sealed class LuxtronikHeatPumpWidgetAccessTests : WidgetAccessTestBase
{
    private static string[] GetValues(IRenderedComponent<LuxtronikHeatPumpWidget> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenTheSubjectsBelowTheHeatPumpAreHidden_ThenTheWidgetShowsNoneOfTheirValues()
    {
        // Arrange
        var heatPump = Attach(new LuxtronikHeatPump(NullLogger<LuxtronikHeatPump>.Instance));
        heatPump.OperatingStatus.OperatingState = LuxtronikOperatingState.Defrost;
        heatPump.Temperatures.Outside.Temperature = 7.5m;
        heatPump.Temperatures.Flow.Temperature = 34.5m;
        heatPump.HotWater.Temperature.Temperature = 48.5m;
        heatPump.Energy.ElectricalPower = 1234m;
        heatPump.Energy.ThermalPower = 5678m;
        var shownMarkup = Render<LuxtronikHeatPumpWidget>(parameters => parameters.Add(widget => widget.Subject, heatPump)).Markup;
        Permissions.NotVisible.Add(heatPump.OperatingStatus);
        Permissions.NotVisible.Add(heatPump.Temperatures.Outside);
        Permissions.NotVisible.Add(heatPump.Temperatures.Flow);
        Permissions.NotVisible.Add(heatPump.HotWater.Temperature);
        Permissions.NotVisible.Add(heatPump.Energy);

        // Act
        var rendered = Render<LuxtronikHeatPumpWidget>(parameters => parameters.Add(widget => widget.Subject, heatPump));

        // Assert
        Assert.Contains("Defrost", shownMarkup, StringComparison.Ordinal);
        Assert.Equal(["-", "-", "-", "-", "-", "-"], GetValues(rendered));
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetShowsThemAsUnknown()
    {
        // Arrange
        var heatPump = Attach(new LuxtronikHeatPump(NullLogger<LuxtronikHeatPump>.Instance));
        heatPump.Temperatures.Outside.Temperature = 7.5m;
        heatPump.Temperatures.Flow.Temperature = 34.5m;
        heatPump.HotWater.Temperature.Temperature = 48.5m;
        heatPump.Energy.ElectricalPower = 1234m;
        heatPump.Energy.ThermalPower = 5678m;
        heatPump.Status = ServiceStatus.Error;
        heatPump.StatusMessage = "Connection lost";
        var shown = Render<LuxtronikHeatPumpWidget>(parameters => parameters.Add(widget => widget.Subject, heatPump));
        var shownSeverity = shown.FindComponent<MudAlert>().Instance.Severity;
        Permissions.CannotRead.Add(Member(heatPump, nameof(LuxtronikHeatPump.Temperatures)));
        Permissions.CannotRead.Add(Member(heatPump, nameof(LuxtronikHeatPump.Status)));
        Permissions.CannotRead.Add(Member(heatPump.Energy, nameof(LuxtronikEnergy.ElectricalPower)));

        // Act
        var rendered = Render<LuxtronikHeatPumpWidget>(parameters => parameters.Add(widget => widget.Subject, heatPump));

        // Assert
        Assert.Equal(["-", "-", "-", "48.5 °C", "-", "5678 W"], GetValues(rendered));
        Assert.Equal(Severity.Error, shownSeverity);
        Assert.Equal(Severity.Normal, rendered.FindComponent<MudAlert>().Instance.Severity);
    }
}
