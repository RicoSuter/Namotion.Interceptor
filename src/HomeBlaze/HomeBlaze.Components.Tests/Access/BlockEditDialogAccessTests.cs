using Bunit;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.Attributes;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Namotion.Interceptor;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Components.Tests.Access;

/// <summary>
/// The edit dialog of a block of a page opens only for a viewer who may open the editor of the subject, as the Edit button
/// of the subject browser decides.
/// </summary>
public sealed class BlockEditDialogAccessTests : WidgetAccessTestBase
{
    private readonly WidgetTestGraph _graph;
    private readonly RecordingDialogService _dialogs;

    public BlockEditDialogAccessTests()
    {
        _graph = WidgetTestGraph.Create(this, "text");
        var (service, recorder) = RecordingDialogService.Create();
        Services.AddSingleton(service);
        _dialogs = recorder;
    }

    protected override ValueTask DisposeFixturesAsync() => _graph.DisposeAsync();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenABlockIsDoubleClickedWhileThePageIsEdited_ThenItsEditDialogOpensOnlyWhenTheViewerMayAdministerIt(bool mayAdminister)
    {
        // Arrange
        var widget = _graph.CreateWidget(typeof(Widget), WidgetTestGraph.PathOf(nameof(AccessTestDevice.Text)));
        if (!mayAdminister)
        {
            Permissions.CannotAdminister.Add(WidgetTestGraph.GetProperty(widget, nameof(Widget.Path)));
        }

        var rendered = Render<SubjectComponent>(parameters => parameters
            .Add(component => component.Subject, widget)
            .Add(component => component.Type, SubjectComponentType.Widget)
            .AddCascadingValue("IsEditing", true)
            .AddCascadingValue(new WidgetSelection()));

        // Act
        rendered.Find("[role='group']").DoubleClick();

        // Assert
        Assert.Equal(mayAdminister ? 1 : 0, _dialogs.ShowCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhenABlockWithoutConfigurationIsDoubleClicked_ThenItsEditDialogOpensOnlyWhenTheViewerMayRunItsEditOperation(bool mayRun)
    {
        // Arrange
        Services.AddSingleton(new SubjectComponentRegistry(
            new TypeProvider().AddAssembly(typeof(Widget).Assembly).AddAssembly(typeof(BlockEditDialogAccessTests).Assembly)));
        var device = new OperationSavedDevice();
        _graph.Device.Widget = device;
        if (!mayRun)
        {
            Permissions.CannotInvoke.Add(device.TryGetMethodMember(nameof(OperationSavedDevice.Save))!);
        }

        // The bar of the selected block renders in the provider of the popovers.
        var popovers = Render<MudPopoverProvider>();
        var rendered = Render<SubjectComponent>(parameters => parameters
            .Add(component => component.Subject, device)
            .Add(component => component.Type, SubjectComponentType.Widget)
            .AddCascadingValue("IsEditing", true)
            .AddCascadingValue(new WidgetSelection()));

        // Act
        rendered.Find("[role='group']").DoubleClick();

        // Assert
        Assert.Equal(mayRun ? 1 : 0, _dialogs.ShowCount);
        Assert.Equal(mayRun ? 1 : 0, popovers.FindAll("[data-testid='edit-subject-button']").Count);
    }
}

/// <summary>A widget of <see cref="OperationSavedDevice"/>, so that it renders as a block of a page.</summary>
[SubjectComponent(SubjectComponentType.Widget, typeof(OperationSavedDevice))]
public sealed class OperationSavedDeviceWidget : ComponentBase, ISubjectComponent
{
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }
}
