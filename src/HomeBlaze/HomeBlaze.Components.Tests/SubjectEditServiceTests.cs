using HomeBlaze.Components.Dialogs;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using Moq;
using MudBlazor;
using Namotion.Interceptor;

namespace HomeBlaze.Components.Tests;

public class SubjectEditServiceTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task WhenTheDialogIsClosed_ThenItTellsWhetherTheChangesWereSaved(bool isCanceled, bool expected)
    {
        // Arrange
        var service = CreateService(isCanceled ? DialogResult.Cancel() : DialogResult.Ok(true), out _);

        // Act
        var isSaved = await service.EditAsync(Mock.Of<IInterceptorSubject>(), "Edit Heating");

        // Assert
        Assert.Equal(expected, isSaved);
    }

    [Fact]
    public async Task WhenTheDialogIsRemovedWithoutAResult_ThenTheChangesWereNotSaved()
    {
        // Arrange
        var service = CreateService(result: null, out _);

        // Act
        var isSaved = await service.EditAsync(Mock.Of<IInterceptorSubject>(), "Edit Heating");

        // Assert
        Assert.False(isSaved);
    }

    [Fact]
    public async Task WhenASubjectIsEdited_ThenTheDialogGetsTheSubjectTheTitleAndTheParametersOfTheEditor()
    {
        // Arrange
        var subject = Mock.Of<IInterceptorSubject>();
        var editorParameters = new Dictionary<string, object?> { ["InitialSection"] = "Second" };
        var service = CreateService(DialogResult.Ok(true), out var dialogService);

        // Act
        await service.EditAsync(subject, "Edit Heating", editorParameters);

        // Assert
        dialogService.Verify(dialogs => dialogs.ShowAsync<SubjectEditDialog>(
            "Edit Heating",
            It.Is<DialogParameters>(parameters =>
                parameters[nameof(SubjectEditDialog.Subject)] == subject &&
                parameters[nameof(SubjectEditDialog.EditorParameters)] == editorParameters),
            It.IsAny<DialogOptions>()));
    }

    private static SubjectEditService CreateService(DialogResult? result, out Mock<IDialogService> dialogService)
    {
        var reference = new Mock<IDialogReference>();
        reference.SetupGet(dialog => dialog.Result).Returns(Task.FromResult(result));

        dialogService = new Mock<IDialogService>();
        dialogService
            .Setup(dialogs => dialogs.ShowAsync<SubjectEditDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(reference.Object);

        return new SubjectEditService(dialogService.Object, new SubjectComponentRegistry(new TypeProvider()));
    }
}
