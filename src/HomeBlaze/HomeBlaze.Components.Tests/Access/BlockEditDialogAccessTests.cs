using Bunit;
using HomeBlaze.Components.Abstractions.Attributes;
using Microsoft.Extensions.DependencyInjection;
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
}
