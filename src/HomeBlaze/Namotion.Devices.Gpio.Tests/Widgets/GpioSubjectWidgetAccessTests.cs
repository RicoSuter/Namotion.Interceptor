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
    public void WhenPinsAndChannelsAreHidden_ThenTheWidgetDoesNotCountThem()
    {
        // Arrange
        var gpio = Attach(new GpioSubject());
        gpio.Pins = new Dictionary<int, GpioPin>
        {
            [1] = new() { Mode = GpioPinMode.Input },
            [2] = new() { Mode = GpioPinMode.Output },
            [3] = new() { Mode = GpioPinMode.Output }
        };
        gpio.AnalogChannels = new Dictionary<int, AnalogChannel> { [0] = new() };
        var shownMarkup = Render<GpioSubjectWidget>(parameters => parameters.Add(widget => widget.Subject, gpio)).Markup;
        Permissions.CannotShow.Add(gpio.Pins[1]);
        Permissions.CannotShow.Add(gpio.Pins[3]);
        Permissions.CannotShow.Add(gpio.AnalogChannels[0]);

        // Act
        var rendered = Render<GpioSubjectWidget>(parameters => parameters.Add(widget => widget.Subject, gpio));

        // Assert
        Assert.Contains("Analog Channels", shownMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain("Analog Channels", rendered.Markup, StringComparison.Ordinal);
        Assert.Equal(["1", "0", "1"], GetValues(rendered));
    }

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
