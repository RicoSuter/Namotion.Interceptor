using Namotion.Interceptor;
using Xunit;

namespace HomeBlaze.Abstractions.Tests;

public class DataDirectoryOwnerExtensionsTests
{
    [Fact]
    public async Task WhenTheContextHasNoProvider_ThenTheDirectoryIsNull()
    {
        // Arrange
        var owner = new DataDirectoryOwnerSubject(InterceptorSubjectContext.Create());

        // Act
        var directory = await owner.GetDataDirectoryAsync(CancellationToken.None);

        // Assert
        Assert.Null(directory);
    }

    [Fact]
    public async Task WhenTheContextHasAProvider_ThenItsDirectoryIsReturned()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create();
        context.AddService<ISubjectDataDirectoryProvider>(new FakeDataDirectoryProvider("/data/Subjects/x"));
        var owner = new DataDirectoryOwnerSubject(context);

        // Act
        var directory = await owner.GetDataDirectoryAsync(CancellationToken.None);

        // Assert
        Assert.Equal("/data/Subjects/x", directory);
    }

    [Fact]
    public async Task WhenTheOwnerIsNoSubject_ThenItThrows()
    {
        // Arrange
        var owner = new PlainDataDirectoryOwner();

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => owner.GetDataDirectoryAsync(CancellationToken.None));
    }

    private sealed class FakeDataDirectoryProvider(string directory) : ISubjectDataDirectoryProvider
    {
        public Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken) =>
            Task.FromResult(directory);
    }

    private sealed class PlainDataDirectoryOwner : IDataDirectoryOwner
    {
        public string? DataDirectoryId { get; set; }
    }
}
