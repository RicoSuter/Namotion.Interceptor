using MudBlazor;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Storage.Blazor.Tests;

public class BlazorSubjectSetupServiceTests
{
    [Fact]
    public async Task WhenNoDialogProviderShowsThePromptAndTheCallerCancels_ThenTheCallIsCanceledInsteadOfWaitingForever()
    {
        // Arrange
        var service = new BlazorSubjectSetupService(new DialogService());
        using var cancellation = new CancellationTokenSource();
        var create = service.CreateSubjectsAsync(new FakeStorageContainer(content: null), (_, _) => Task.CompletedTask, cancellation.Token);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => create.WaitAsync(TestTimeouts.Default));
    }
}
