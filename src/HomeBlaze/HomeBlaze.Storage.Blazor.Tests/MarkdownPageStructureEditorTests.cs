using HomeBlaze.Components;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Storage.Blazor.Files;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MudBlazor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Storage.Blazor.Tests;

/// <summary>
/// The structure editor of a page changes it only while the viewer may administer the member of the folder that holds the
/// file, asked again for every save.
/// </summary>
public class MarkdownPageStructureEditorTests
{
    private readonly Mock<IDialogService> _dialogService = new(MockBehavior.Strict);
    private readonly List<string> _snackbarMessages = [];

    [Fact]
    public async Task WhenTheStructureEditorSavesAfterTheFlagWasCleared_ThenTheSaveIsRefused()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var permissions = new TestUserPermissions { IsFullAdministrator = true };
        var editor = CreateEditor(graph.Page, permissions);
        var segment = graph.Page.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("Some text."));
        var holdingMember = graph.Storage.TryGetRegisteredSubject()!.TryGetProperty(nameof(FluentStorageContainer.Children))!;
        var content = await graph.ReadTextAsync("page.md");
        var canChangeBefore = editor.GetActions(segment).CanDelete;

        // Clearing the administrator setting while the dialog is open takes the administration of the folder away.
        _dialogService
            .Setup(service => service.ShowMessageBoxAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<DialogOptions?>()))
            .ReturnsAsync(() =>
            {
                permissions.IsFullAdministrator = false;
                permissions.CannotAdminister.Add(holdingMember);
                return true;
            });

        // Act
        await editor.DeleteAsync(segment);

        // Assert
        Assert.True(canChangeBefore);
        Assert.Equal(content, await graph.ReadTextAsync("page.md"));
        Assert.Contains(AccessDeniedTexts.Administer, _snackbarMessages);
        Assert.Equal(default, editor.GetActions(segment));
    }

    [Fact]
    public async Task WhenTheViewerMayAdministerTheFolderThatHoldsThePage_ThenTheStructureEditorDeletesText()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var editor = CreateEditor(graph.Page, new TestUserPermissions { IsFullAdministrator = true });
        var segment = graph.Page.Children.Values.OfType<HtmlSegment>().Single(candidate => candidate.Html.Contains("Some text."));
        _dialogService
            .Setup(service => service.ShowMessageBoxAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<DialogOptions?>()))
            .ReturnsAsync(true);

        // Act
        await editor.DeleteAsync(segment);

        // Assert
        Assert.DoesNotContain("Some text.", await graph.ReadTextAsync("page.md"));
        Assert.DoesNotContain(AccessDeniedTexts.Administer, _snackbarMessages);
    }

    private MarkdownPageStructureEditor CreateEditor(MarkdownFile page, TestUserPermissions permissions)
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var snackbar = new Mock<ISnackbar>();
        snackbar
            .Setup(instance => instance.Add(It.IsAny<string>(), It.IsAny<Severity>(), It.IsAny<Action<SnackbarOptions>>(), It.IsAny<string>()))
            .Callback((string message, Severity _, Action<SnackbarOptions>? _, string? _) => _snackbarMessages.Add(message));
        return new MarkdownPageStructureEditor(
            page,
            new WidgetSelection(),
            new SubjectComponent(),
            null,
            _dialogService.Object,
            snackbar.Object,
            new SubjectFactory(services, new ConfigurableSubjectSerializer(new TypeProvider(), services)),
            NullLogger.Instance,
            permissions,
            () => false);
    }
}
