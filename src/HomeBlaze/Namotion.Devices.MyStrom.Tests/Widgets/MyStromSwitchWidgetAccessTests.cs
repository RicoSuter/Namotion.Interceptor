using Bunit;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Devices.MyStrom.HomeBlaze;
using Xunit;

namespace Namotion.Devices.MyStrom.Tests.Widgets;

/// <summary>
/// The widget shows only the values the viewer may read.
/// </summary>
public sealed class MyStromSwitchWidgetAccessTests : WidgetAccessTestBase
{
    private static string[] GetValues(IRenderedComponent<MyStromSwitchWidget> rendered) =>
        rendered.FindAll(".mud-typography-h5").Select(value => value.TextContent.Trim()).ToArray();

    [Fact]
    public void WhenMembersAreNotReadable_ThenTheWidgetLeavesThemOutOrShowsThemAsMissing()
    {
        // Arrange
        var subject = Attach(new MyStromSwitch(new TestHttpClientFactory(), NullLogger<MyStromSwitch>.Instance));
        subject.IsOn = false;
        subject.MeasuredPower = 42m;
        subject.Temperature = 21m;
        var shown = Render<MyStromSwitchWidget>(parameters => parameters.Add(widget => widget.Subject, subject));
        var shownValues = GetValues(shown);
        var shownMarkup = shown.Markup;
        Permissions.CannotRead.Add(Member(subject, nameof(MyStromSwitch.IsOn)));
        Permissions.CannotRead.Add(Member(subject, nameof(MyStromSwitch.IsConnected)));

        // Act
        var rendered = Render<MyStromSwitchWidget>(parameters => parameters.Add(widget => widget.Subject, subject));

        // Assert
        Assert.Equal("Off", shownValues[2]);
        Assert.Contains("Disconnected", shownMarkup, StringComparison.Ordinal);
        Assert.Equal([shownValues[0], shownValues[1], "—"], GetValues(rendered));
        Assert.DoesNotContain("onnected", rendered.Markup, StringComparison.Ordinal);
    }

    private sealed class TestHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
