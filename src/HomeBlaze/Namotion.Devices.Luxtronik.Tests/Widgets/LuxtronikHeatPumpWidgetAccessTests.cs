using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Luxtronik.Enums;
using Namotion.Devices.Luxtronik.HomeBlaze;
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
        Permissions.CannotShow.Add(heatPump.OperatingStatus);
        Permissions.CannotShow.Add(heatPump.Temperatures.Outside);
        Permissions.CannotShow.Add(heatPump.Temperatures.Flow);
        Permissions.CannotShow.Add(heatPump.HotWater.Temperature);
        Permissions.CannotShow.Add(heatPump.Energy);

        // Act
        var rendered = Render<LuxtronikHeatPumpWidget>(parameters => parameters.Add(widget => widget.Subject, heatPump));

        // Assert
        Assert.Contains("Defrost", shownMarkup, StringComparison.Ordinal);
        Assert.Equal(["-", "-", "-", "-", "-", "-"], GetValues(rendered));
    }
}
