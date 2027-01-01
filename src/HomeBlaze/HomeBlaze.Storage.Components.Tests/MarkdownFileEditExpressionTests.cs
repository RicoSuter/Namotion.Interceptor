using BlazorMonaco;
using BlazorMonaco.Editor;
using Bunit;
using HomeBlaze.Components.Abstractions;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Services;
using HomeBlaze.Storage.Components.Files;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Sections;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using MudBlazor;
using Position = BlazorMonaco.Position;

namespace HomeBlaze.Storage.Components.Tests;

/// <summary>
/// The edit action of the page editor applies to the text and the cursor as they are when it is clicked, and not to the
/// region that the editor matched before the last change of the text.
/// </summary>
public sealed class MarkdownFileEditExpressionTests : WidgetAccessTestBase
{
    private const string MarkdownEditorModule = "./_content/HomeBlaze.Storage.Components/Files/MarkdownSourceEditor.razor.js";

    private readonly Mock<IDialogService> _dialogService = new();

    public MarkdownFileEditExpressionTests()
    {
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
    }

    [Fact]
    public async Task WhenTheExpressionIsEditedBeforeTheLastTypedCharacterArrived_ThenTheCurrentTextIsEdited()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var file = await graph.AddPageAsync("expression.md", "A {{ motor/Spee }} B");
        var (page, editor) = RenderEditor(graph, file);
        var position = new Position { LineNumber = 1, Column = 12 };
        await MoveCursorAsync(page, editor, position);

        // The last character is in the editor, and its change has not arrived at the server.
        JSInterop.Setup<string>("blazorMonaco.editor.getValue", _ => true).SetResult("A {{ motor/Speed }} B");
        JSInterop.Setup<Position>("blazorMonaco.editor.getPosition", _ => true).SetResult(position);

        DialogParameters? shownParameters = null;
        var dialog = new Mock<IDialogReference>();
        dialog.Setup(reference => reference.Result).Returns(Task.FromResult<DialogResult?>(DialogResult.Ok("motor/Torque")));
        _dialogService
            .Setup(service => service.ShowAsync(It.IsAny<Type>(), It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync((Type _, string _, DialogParameters parameters, DialogOptions _) =>
            {
                shownParameters = parameters;
                return dialog.Object;
            });

        // Act
        await page.Find("[data-testid='edit-expression-button']").ClickAsync(new());

        // Assert
        await page.WaitForAssertionAsync(() => Assert.NotNull(shownParameters));
        Assert.Equal("motor/Speed", shownParameters!["SelectedPath"]);
        await page.WaitForAssertionAsync(async () => Assert.Equal("A {{ motor/Torque }} B", await graph.ReadTextAsync("expression.md")));
    }

    [Fact]
    public async Task WhenTheCursorIsNoLongerInTheExpression_ThenNothingIsEdited()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var file = await graph.AddPageAsync("expression.md", "A {{ motor/Speed }} B");
        var (page, editor) = RenderEditor(graph, file);
        await MoveCursorAsync(page, editor, new Position { LineNumber = 1, Column = 12 });
        JSInterop.Setup<string>("blazorMonaco.editor.getValue", _ => true).SetResult("A B");
        JSInterop.Setup<Position>("blazorMonaco.editor.getPosition", _ => true).SetResult(new Position { LineNumber = 1, Column = 3 });

        // Act
        await page.Find("[data-testid='edit-expression-button']").ClickAsync(new());

        // Assert
        _dialogService.VerifyNoOtherCalls();
        Assert.Empty(page.FindAll("[data-testid='edit-expression-button']"));
    }

    [Fact]
    public async Task WhenTheExpressionComesBackAfterTheActionFoundNone_ThenTheActionShowsAgain()
    {
        // Arrange
        var graph = await PageTestGraph.CreateAsync("Some text.");
        var file = await graph.AddPageAsync("expression.md", "A {{ motor/Speed }} B");
        var (page, editor) = RenderEditor(graph, file);
        var position = new Position { LineNumber = 1, Column = 12 };
        await MoveCursorAsync(page, editor, position);
        JSInterop.Setup<string>("blazorMonaco.editor.getValue", _ => true).SetResult("A B");
        JSInterop.Setup<Position>("blazorMonaco.editor.getPosition", _ => true).SetResult(position);
        await page.Find("[data-testid='edit-expression-button']").ClickAsync(new());
        await page.WaitForAssertionAsync(() => Assert.Empty(page.FindAll("[data-testid='edit-expression-button']")));

        // Act & Assert: an undo restores the text, and the cursor is where it was.
        await MoveCursorAsync(page, editor, position);
    }

    private static async Task MoveCursorAsync(
        IRenderedComponent<IComponent> page, IRenderedComponent<MarkdownSourceEditor> editor, Position position)
    {
        await editor.InvokeAsync(editor.Instance.RefreshDecorationsAsync);
        var codeEditor = page.FindComponent<DisposeAwareCodeEditor>();
        await codeEditor.InvokeAsync(() => codeEditor.Instance.OnDidChangeCursorPosition.InvokeAsync(
            new CursorPositionChangedEvent { Position = position }));
        await page.WaitForAssertionAsync(() => Assert.NotNull(page.Find("[data-testid='edit-expression-button']")));
    }

    private (IRenderedComponent<IComponent> Page, IRenderedComponent<MarkdownSourceEditor> Editor) RenderEditor(
        PageTestGraph graph, HomeBlaze.Storage.Files.MarkdownFile file)
    {
        var module = JSInterop.SetupModule(MarkdownEditorModule);
        module.Mode = JSRuntimeMode.Loose;
        module.Setup<bool>("isCoarsePointer").SetResult(false);
        Services.AddSingleton(graph.Services.GetRequiredService<ConfigurableSubjectSerializer>());
        Services.AddSingleton(graph.Services.GetRequiredService<SubjectFactory>());
        Services.AddSingleton(graph.Services.GetRequiredService<TypeProvider>());
        Services.AddSingleton(Mock.Of<ISubjectEditService>());
        Services.AddSingleton(_dialogService.Object);

        // The actions of the editor render in the head of the page.
        var page = Render(builder =>
        {
            builder.OpenComponent<SectionOutlet>(0);
            builder.AddAttribute(1, nameof(SectionOutlet.SectionName), "EditActions");
            builder.CloseComponent();
            builder.OpenComponent<MarkdownFileEditComponent>(2);
            builder.AddAttribute(3, nameof(MarkdownFileEditComponent.Subject), file);
            builder.CloseComponent();
        });
        page.WaitForAssertion(() => Assert.True(page.HasComponent<DisposeAwareCodeEditor>()));
        return (page, page.FindComponent<MarkdownSourceEditor>());
    }
}
