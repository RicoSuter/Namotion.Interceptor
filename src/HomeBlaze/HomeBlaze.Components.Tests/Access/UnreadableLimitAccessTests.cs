using Bunit;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>The limits a property declares, which the viewer may not read while they may read and write the property.</summary>
public sealed class UnreadableLimitAccessTests : WidgetAccessTestBase
{

    private readonly WidgetTestGraph _graph;
    private int _limitReads;

    public UnreadableLimitAccessTests()
    {
        _graph = WidgetTestGraph.Create(this, "Text");
        _graph.Device.Speed = 500;
    }

    protected override async ValueTask DisposeFixturesAsync()
    {
        await _graph.DisposeAsync();
    }

    [Theory]
    [InlineData(typeof(Gauge), true, "50")]
    [InlineData(typeof(Gauge), false, "40")]
    [InlineData(typeof(Progress), true, "50")]
    [InlineData(typeof(Progress), false, "40")]
    public void WhenTheLimitOfAPercentIsNotReadable_ThenTheWidgetShowsItInTheRangeOfAPercent(Type widgetType, bool isReadable, string expectedPercent)
    {
        // Arrange
        AddLimit(nameof(AccessTestDevice.Level), KnownAttributes.Maximum, 0.8, isReadable);

        // Act
        var rendered = Render(widgetType, nameof(AccessTestDevice.Level));

        // Assert
        Assert.Equal(expectedPercent, rendered.Find("[data-percent]").GetAttribute("data-percent"));
        Assert.Equal(isReadable, _limitReads > 0);
    }

    [Theory]
    [InlineData(typeof(Gauge))]
    [InlineData(typeof(Progress))]
    [InlineData(typeof(Slider))]
    public void WhenALimitOfANumberIsNotReadable_ThenTheWidgetNeedsARangeAsWithoutTheLimit(Type widgetType)
    {
        // Arrange
        AddLimit(nameof(AccessTestDevice.Speed), KnownAttributes.Minimum, 0, isReadable: true);
        AddLimit(nameof(AccessTestDevice.Speed), KnownAttributes.Maximum, 3000, isReadable: false);

        // Act
        var rendered = Render(widgetType, nameof(AccessTestDevice.Speed));

        // Assert
        Assert.Contains(ValueRangeResolver.MissingRangeError, rendered.Markup);
        Assert.DoesNotContain("3000", ShownTextAndAttributes(rendered));
    }

    [Fact]
    public void WhenALimitOfANumberIsNotReadable_ThenAControlShowsTheValueWithoutASlider()
    {
        // Arrange
        AddLimit(nameof(AccessTestDevice.Speed), KnownAttributes.Minimum, 0, isReadable: true);
        AddLimit(nameof(AccessTestDevice.Speed), KnownAttributes.Maximum, 3000, isReadable: false);

        // Act
        var rendered = Render(typeof(Control), nameof(AccessTestDevice.Speed));

        // Assert
        Assert.Empty(rendered.FindComponents<MudSlider<double>>());
        Assert.Contains("500", rendered.Find("[data-testid='control-value']").TextContent);
    }

    [Theory]
    [InlineData(typeof(Gauge))]
    [InlineData(typeof(Progress))]
    public void WhenTheWidgetHasItsOwnLimit_ThenTheUnreadableOneChangesNothing(Type widgetType)
    {
        // Arrange
        AddLimit(nameof(AccessTestDevice.Speed), KnownAttributes.Minimum, 0, isReadable: true);
        AddLimit(nameof(AccessTestDevice.Speed), KnownAttributes.Maximum, 3000, isReadable: false);

        // Act
        var rendered = Render(widgetType, nameof(AccessTestDevice.Speed), maximum: 1000);

        // Assert
        Assert.Equal("50", rendered.Find("[data-percent]").GetAttribute("data-percent"));
    }

    [Theory]
    [InlineData(typeof(Slider), KnownAttributes.Minimum)]
    [InlineData(typeof(Slider), KnownAttributes.Maximum)]
    [InlineData(typeof(Control), KnownAttributes.Minimum)]
    [InlineData(typeof(Control), KnownAttributes.Maximum)]
    public async Task WhenTheLimitOfAPercentIsNotReadable_ThenTheSliderIsDisabledAndWritesNothing(Type widgetType, string unreadableLimit)
    {
        // Arrange
        AddLimit(nameof(AccessTestDevice.Level), KnownAttributes.Minimum, 0.2, isReadable: unreadableLimit != KnownAttributes.Minimum);
        AddLimit(nameof(AccessTestDevice.Level), KnownAttributes.Maximum, 0.8, isReadable: unreadableLimit != KnownAttributes.Maximum);

        // Act
        var rendered = Render(widgetType, nameof(AccessTestDevice.Level));
        await ReleaseAsync(rendered, unreadableLimit == KnownAttributes.Minimum ? 0 : 100);

        // Assert
        var slider = rendered.FindComponent<MudSlider<double>>();
        Assert.True(slider.Instance.Disabled);
        Assert.Single(rendered.FindAll($"[title='{AccessDeniedTexts.Tooltip}']"));
        Assert.Equal(unreadableLimit == KnownAttributes.Minimum ? (0, 80) : (20, 100), (slider.Instance.Min, slider.Instance.Max));
        Assert.Equal(0.4, _graph.Device.Level);
    }

    [Theory]
    [InlineData(typeof(Slider))]
    [InlineData(typeof(Control))]
    public async Task WhenEveryLimitIsReadableOrSetOnTheWidget_ThenTheSliderWritesInsideThem(Type widgetType)
    {
        // Arrange
        AddLimit(nameof(AccessTestDevice.Level), KnownAttributes.Minimum, 0.2, isReadable: true);
        AddLimit(nameof(AccessTestDevice.Level), KnownAttributes.Maximum, 0.8, isReadable: false);

        // Act
        var rendered = Render(widgetType, nameof(AccessTestDevice.Level), maximum: 0.6);
        await ReleaseAsync(rendered, 100);

        // Assert
        Assert.False(rendered.FindComponent<MudSlider<double>>().Instance.Disabled);
        Assert.Equal(0.6, _graph.Device.Level);
    }

    [Theory]
    [InlineData(typeof(Slider), 0.4)]
    [InlineData(typeof(Control), 0.8)]
    public async Task WhenALimitBecomesUnreadableAfterTheSliderWasRendered_ThenNoValueOutsideItIsWritten(Type widgetType, double expectedLevel)
    {
        // Arrange: a slider finds out that the limit is hidden, a control still writes inside the limit it was rendered with.
        var limit = AddLimit(nameof(AccessTestDevice.Level), KnownAttributes.Maximum, 0.8, isReadable: true);
        var rendered = Render(widgetType, nameof(AccessTestDevice.Level));
        Permissions.CannotRead.Add(limit);

        // Act
        await ReleaseAsync(rendered, 100);

        // Assert
        Assert.Equal(expectedLevel, _graph.Device.Level);
    }

    // Releases the thumb as the browser does, also on a disabled slider. The slider can be a new one afterwards.
    private static Task ReleaseAsync(IRenderedComponent<SubjectComponent> rendered, double sliderValue)
    {
        var slider = rendered.FindComponent<MudSlider<double>>().Instance;
        return rendered.InvokeAsync(() => slider.ValueChanged.InvokeAsync(sliderValue));
    }

    private RegisteredSubjectProperty AddLimit(string member, string attributeName, double value, bool isReadable)
    {
        var limit = _graph.GetProperty(member).AddAttribute<double>(attributeName, _ =>
        {
            _limitReads++;
            return value;
        });
        _limitReads = 0;
        if (!isReadable)
        {
            Permissions.CannotRead.Add(limit);
        }

        return limit;
    }

    private IRenderedComponent<SubjectComponent> Render(Type widgetType, string member, double? maximum = null)
    {
        var widget = _graph.CreateWidget(widgetType, WidgetTestGraph.PathOf(member));
        if (maximum is not null)
        {
            widgetType.GetProperty("Maximum")!.SetValue(widget, maximum);
        }

        return _graph.RenderWidget(widget);
    }
}
