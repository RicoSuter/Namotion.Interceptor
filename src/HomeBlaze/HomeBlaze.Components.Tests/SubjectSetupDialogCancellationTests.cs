using HomeBlaze.Components.Dialogs;
using Moq;
using MudBlazor;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Components.Tests;

public class SubjectSetupDialogCancellationTests
{
    [Fact]
    public async Task WhenTheCallerCancelsWhileTheDialogIsOpen_ThenTheDialogIsClosedAndTheWaitIsCanceled()
    {
        // Arrange
        var neverClosed = new TaskCompletionSource<DialogResult?>();
        var dialog = new Mock<IDialogReference>();
        dialog.SetupGet(reference => reference.Result).Returns(neverClosed.Task);
        var dialogService = new Mock<IDialogService>(MockBehavior.Strict);
        dialogService
            .Setup(service => service.ShowAsync<SubjectSetupDialog>(It.IsAny<string>(), It.IsAny<DialogParameters>(), It.IsAny<DialogOptions>()))
            .ReturnsAsync(dialog.Object);
        using var cancellation = new CancellationTokenSource();
        var show = SubjectSetupDialog.ShowAsync(dialogService.Object, cancellationToken: cancellation.Token);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => show.WaitAsync(TestTimeouts.Default));
        dialog.Verify(reference => reference.Close(It.Is<DialogResult>(result => result.Canceled)), Times.Once);
    }

    [Fact]
    public async Task WhenNoDialogProviderShowsTheDialogAndTheCallerCancels_ThenTheWaitIsCanceled()
    {
        // Arrange
        var dialogService = new DialogService();
        using var cancellation = new CancellationTokenSource();
        var show = SubjectSetupDialog.ShowAsync(dialogService, cancellationToken: cancellation.Token);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => show.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheTokenIsCanceledBeforeTheCall_ThenNoDialogIsShown()
    {
        // Arrange
        var dialogService = new Mock<IDialogService>(MockBehavior.Strict);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SubjectSetupDialog.ShowAsync(dialogService.Object, cancellationToken: new CancellationToken(canceled: true)));
    }
}
