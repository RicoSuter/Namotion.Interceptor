using Bunit;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Components.Controls;
using HomeBlaze.Components.Dialogs;
using HomeBlaze.Components.Tests.Models;
using HomeBlaze.Samples;
using HomeBlaze.Samples.Components;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>The widget of the sample motor, which plugin authors copy, changes its target speed only through the <see cref="PropertyWriter"/>.</summary>
public sealed class MotorWidgetAccessTests : WidgetAccessTestBase
{
    private readonly PersistenceTestGraph _graph = new();
    private readonly Motor _motor;

    public MotorWidgetAccessTests()
    {
        Services.AddSingleton(_graph.RootManager);
        Services.AddSingleton(TimeProvider.System);
        Services.AddScoped<PropertyWriter>();
        Services.AddSingleton(new SubjectPathResolver(_graph.Context, () => null));
        Services.AddSingleton(new SubjectComponentRegistry(new TypeProvider().AddAssembly(typeof(Motor).Assembly)));
        Services.AddScoped<ISubjectEditService, SubjectEditService>();
        _motor = new Motor(_graph.Context) { TargetSpeed = 1000 };
    }

    protected override ValueTask DisposeFixturesAsync()
    {
        _graph.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task WhenTheViewerMayNotAdministerTheTargetSpeed_ThenTheSliderIsDisabledAndAChangeIsRefused()
    {
        // Arrange
        Permissions.CannotAdminister.Add(_motor.TryGetRegisteredSubject()!.TryGetProperty(nameof(Motor.TargetSpeed))!);
        var widget = RenderWidget();
        var slider = widget.FindComponent<MudSlider<int>>();

        // Act
        await widget.InvokeAsync(() => slider.Instance.ValueChanged.InvokeAsync(2000));

        // Assert
        Assert.True(slider.Instance.Disabled);
        Assert.Equal(1000, _motor.TargetSpeed);
    }

    [Fact]
    public async Task WhenTheViewerMayAdministerTheTargetSpeed_ThenTheSliderChangesIt()
    {
        // Arrange
        var widget = RenderWidget();
        var slider = widget.FindComponent<MudSlider<int>>();

        // Act
        await widget.InvokeAsync(() => slider.Instance.ValueChanged.InvokeAsync(2000));

        // Assert
        Assert.False(slider.Instance.Disabled);
        Assert.Equal(2000, _motor.TargetSpeed);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenTheTargetSpeedIsNotReadable_ThenNeitherTheTextNorTheSliderNorTheBarTellsIt(bool isEditing)
    {
        // Arrange
        _motor.CurrentSpeed = 500;
        Permissions.CannotRead.Add(_motor.TryGetRegisteredSubject()!.TryGetProperty(nameof(Motor.TargetSpeed))!);

        // Act
        var widget = RenderWidget(isEditing);

        // Assert
        var shown = ShownTextAndAttributes(widget);
        Assert.Contains("500", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("1000", shown, StringComparison.Ordinal);
        Assert.False(widget.HasComponent<MudSlider<int>>());
        Assert.False(widget.HasComponent<MudProgressLinear>());
    }

    [Fact]
    public void WhenTheTemperatureAndTheStatusAreNotReadable_ThenNoColorTellsThem()
    {
        // Arrange
        _motor.Temperature = 80m;
        _motor.Status = MotorStatus.Error;
        var shown = RenderWidget(isEditing: false);
        var shownColors = shown.FindComponents<MudIcon>().Select(icon => icon.Instance.Color).ToArray();
        Permissions.CannotRead.Add(_motor.TryGetRegisteredSubject()!.TryGetProperty(nameof(Motor.Temperature))!);
        Permissions.CannotRead.Add(_motor.TryGetRegisteredSubject()!.TryGetProperty(nameof(Motor.Status))!);

        // Act
        var hidden = RenderWidget(isEditing: false);

        // Assert
        Assert.Equal([Color.Error, Color.Error], shownColors);
        Assert.All(hidden.FindComponents<MudIcon>(), icon => Assert.Equal(Color.Default, icon.Instance.Color));
        Assert.DoesNotContain("80", hidden.Find(".mud-paper").TextContent, StringComparison.Ordinal);
        Assert.Empty(hidden.FindAll(".mud-chip"));
    }

    [Fact]
    public void WhenTheViewerLosesReadAccessWhileThePageShowsTheWidget_ThenTheWidgetRendersAgainWithoutTheValue()
    {
        // Arrange
        var host = Render<SubjectComponent>(parameters => parameters
            .Add(component => component.Subject, _motor)
            .Add(component => component.Type, SubjectComponentType.Widget));
        var widget = host.FindComponent<MotorWidgetComponent>();
        Assert.Contains("1000", ShownTextAndAttributes(widget), StringComparison.Ordinal);

        // Act
        Permissions.CannotRead.Add(_motor.TryGetRegisteredSubject()!.TryGetProperty(nameof(Motor.TargetSpeed))!);
        Permissions.RaiseChanged();

        // Assert
        widget.WaitForAssertion(() => Assert.DoesNotContain("1000", ShownTextAndAttributes(widget), StringComparison.Ordinal));
    }

    private IRenderedComponent<MotorWidgetComponent> RenderWidget(bool isEditing = true) =>
        Render<MotorWidgetComponent>(parameters => parameters
            .Add(component => component.Subject, _motor)
            .AddCascadingValue("IsEditing", isEditing));
}
