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
        Permissions.NotVisible.Add(gateway.OutdoorSensor);
        Permissions.NotVisible.Add(gateway.IndoorSensor);
        Permissions.NotVisible.Add(gateway.RainGauge);
        Permissions.NotVisible.Add(gateway.ChannelSensors[1]);

        // Act
        var rendered = Render<EcowittGatewayWidget>(parameters => parameters.Add(widget => widget.Subject, gateway));

        // Assert
        Assert.Equal(6, GetValues(shown).Length);
        Assert.Equal(["1"], GetValues(rendered));
    }

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOutOrShowsThemAsMissing()
    {
        // Arrange
        var gateway = Attach(new EcowittGateway(new TestHttpClientFactory(), NullLogger<EcowittGateway>.Instance) { HostAddress = "192.0.2.7" });
        gateway.OutdoorSensor = new EcowittOutdoorSensor { Temperature = 21.5m, Humidity = 0.43m };
        gateway.IndoorSensor = new EcowittIndoorSensor { Temperature = 19.3m };
        var shown = Render<EcowittGatewayWidget>(parameters => parameters.Add(widget => widget.Subject, gateway));
        var shownMarkup = shown.Markup;
        Permissions.CannotRead.Add(Member(gateway, nameof(EcowittGateway.Title)));
        Permissions.CannotRead.Add(Member(gateway, nameof(EcowittGateway.HostAddress)));
        Permissions.CannotRead.Add(Member(gateway, nameof(EcowittGateway.IsConnected)));
        Permissions.CannotRead.Add(Member(gateway, nameof(EcowittGateway.IndoorSensor)));
        Permissions.CannotRead.Add(Member(gateway.OutdoorSensor, nameof(EcowittOutdoorSensor.Temperature)));

        // Act
        var rendered = Render<EcowittGatewayWidget>(parameters => parameters.Add(widget => widget.Subject, gateway));

        // Assert
        Assert.Contains("192.0.2.7", shownMarkup, StringComparison.Ordinal);
        Assert.Contains("Disconnected", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("192.0.2.7", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("onnected", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(["\u2014 °C", "43 %"], GetValues(rendered));
    }

    [Fact]
    public void WhenASensorIsHidden_ThenTheEditComponentDoesNotListIt()
    {
        // Arrange
        var gateway = Attach(new EcowittGateway(new TestHttpClientFactory(), NullLogger<EcowittGateway>.Instance));
        gateway.ChannelSensors = [new EcowittChannelSensor(1), new EcowittChannelSensor(2)];
        Permissions.NotVisible.Add(gateway.ChannelSensors[1]);

        // Act
        var rendered = Render<EcowittGatewayEditComponent>(parameters => parameters.Add(component => component.Subject, gateway));

        // Assert
        Assert.Contains("ch:1", rendered.Markup, StringComparison.Ordinal);
        Assert.DoesNotContain("ch:2", rendered.Markup, StringComparison.Ordinal);
    }
}
