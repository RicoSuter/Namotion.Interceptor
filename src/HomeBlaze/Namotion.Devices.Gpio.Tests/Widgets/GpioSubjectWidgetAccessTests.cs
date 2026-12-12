using Bunit;
using HomeBlaze.Components.Tests.Access;
using Namotion.Devices.Gpio.HomeBlaze;
using Namotion.Interceptor;
using Xunit;

namespace Namotion.Devices.Gpio.Tests.Widgets;

/// <summary>
/// The widget leaves out the subjects below the device that the viewer may not see.
/// </summary>
public sealed class GpioSubjectWidgetAccessTests : WidgetAccessTestBase
{
    private static string[] GetValues(IRenderedComponent<GpioSubjectWidget> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenTheModeOfAPinIsNotReadable_ThenTheWidgetLeavesOutTheCountsOfInputsAndOutputs()
    {
        // Arrange
        var gpio = Attach(new GpioSubject());
        gpio.Pins = new Dictionary<int, GpioPin>
        {
            [1] = new() { Mode = GpioPinMode.Input },
            [2] = new() { Mode = GpioPinMode.Output }
        };
        Permissions.CannotRead.Add(Member(gpio.Pins[2], nameof(GpioPin.Mode)));

        // Act
        var rendered = Render<GpioSubjectWidget>(parameters => parameters.Add(widget => widget.Subject, gpio));

        // Assert
        Assert.Equal(["2"], GetValues(rendered));
    }

    [Fact]
    public void WhenThePinsAreNotReadable_ThenTheWidgetCountsNothing()
    {
        // Arrange
        var gpio = Attach(new GpioSubject());
        gpio.Pins = new Dictionary<int, GpioPin> { [1] = new() { Mode = GpioPinMode.Input } };
        Permissions.CannotRead.Add(Member(gpio, nameof(GpioSubject.Pins)));

        // Act
        var rendered = Render<GpioSubjectWidget>(parameters => parameters.Add(widget => widget.Subject, gpio));

        // Assert
        Assert.Empty(GetValues(rendered));
    }
}
