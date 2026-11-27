using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.Ecowitt.HomeBlaze;
using Namotion.Devices.Ecowitt.Sensors;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Ecowitt.Tests.Widgets;

/// <summary>
/// The widget leaves out the subjects below the device that the viewer may not see.
/// </summary>
public sealed class EcowittGatewayWidgetAccessTests : WidgetAccessTestBase
{
    public EcowittGatewayWidgetAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    private static string[] GetValues(IRenderedComponent<EcowittGatewayWidget> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenTheSensorsAreHidden_ThenTheWidgetShowsNoneOfTheirValues()
    {
        // Arrange
        var gateway = Attach(new EcowittGateway(new TestHttpClientFactory(), NullLogger<EcowittGateway>.Instance));
        gateway.OutdoorSensor = new EcowittOutdoorSensor { Temperature = 21.5m, Humidity = 0.43m, WindSpeed = 3.4m };
        gateway.IndoorSensor = new EcowittIndoorSensor { Temperature = 19.3m };
        gateway.RainGauge = new EcowittRainGauge("rain") { RainRate = 2.7m };
        gateway.ChannelSensors = [new EcowittChannelSensor(1), new EcowittChannelSensor(2)];
        var shown = Render<EcowittGatewayWidget>(parameters => parameters.Add(widget => widget.Subject, gateway));
        Permissions.CannotShow.Add(gateway.OutdoorSensor);
        Permissions.CannotShow.Add(gateway.IndoorSensor);
        Permissions.CannotShow.Add(gateway.RainGauge);
        Permissions.CannotShow.Add(gateway.ChannelSensors[1]);

        // Act
        var rendered = Render<EcowittGatewayWidget>(parameters => parameters.Add(widget => widget.Subject, gateway));

        // Assert
        Assert.Equal(6, GetValues(shown).Length);
        Assert.Equal(["1"], GetValues(rendered));
    }

    [Fact]
    public void WhenASensorIsHidden_ThenTheEditComponentDoesNotListIt()
    {
        // Arrange
        var gateway = Attach(new EcowittGateway(new TestHttpClientFactory(), NullLogger<EcowittGateway>.Instance));
        gateway.ChannelSensors = [new EcowittChannelSensor(1), new EcowittChannelSensor(2)];
        Permissions.CannotShow.Add(gateway.ChannelSensors[1]);

        // Act
        var rendered = Render<EcowittGatewayEditComponent>(parameters => parameters.Add(component => component.Subject, gateway));

        // Assert
        Assert.Contains("ch:1", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ch:2", rendered.Markup, StringComparison.Ordinal);
    }
}
