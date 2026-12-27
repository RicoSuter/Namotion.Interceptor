using HomeBlaze.Abstractions;
using HomeBlaze.Services.DataDirectories;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Services.Tests.DataDirectories;

public class SubjectDataDirectoriesAssignmentTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), $"homeblaze-data-{Guid.NewGuid():N}");
    private readonly IInterceptorSubjectContext _context = InterceptorSubjectContext.Create().WithRegistry();
    private readonly RecordingConfigurationWriter _writer = new();
    private readonly TaskCompletionSource<IInterceptorSubject> _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SubjectDataDirectoriesAssignmentTests()
    {
        Directory.CreateDirectory(_dataDirectory);
    }

    [Fact]
    public async Task WhenTheGraphHasNotSettled_ThenTheRequestWaits()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories(settle: false);
        var owner = new OwnerSubject(_context);

        // Act
        var request = dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);

        // Assert
        Assert.False(request.IsCompleted);
        _settled.SetResult(new ParentSubject(_context));
        await request.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenARequestWaitsForTheGraphToSettle_ThenAWarningNamingWhatIsStillLoadingIsLoggedEveryTenSeconds()
    {
        // Arrange
        var timeProvider = new FakeTimeProvider();
        var logger = new RecordingLogger<SubjectDataDirectories>();
        var dataDirectories = new SubjectDataDirectories(
            _dataDirectory,
            cancellationToken => _settled.Task.WaitAsync(cancellationToken),
            _ => _writer,
            (_, _) => Task.CompletedTask,
            timeProvider,
            logger,
            () => ["/Devices", "/Pages"]);
        var request = dataDirectories.GetDataDirectoryAsync(new OwnerSubject(_context), CancellationToken.None);

        // Act
        timeProvider.Advance(TimeSpan.FromSeconds(10));
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Warnings.Count >= 1);
        timeProvider.Advance(TimeSpan.FromSeconds(10));
        await AsyncTestHelpers.WaitUntilAsync(() => logger.Warnings.Count >= 2);

        // Assert
        Assert.All(logger.Warnings, warning => Assert.Equal("1 data folder requests wait for the graph to settle; still loading: /Devices, /Pages.", warning));
        Assert.False(request.IsCompleted);
        dataDirectories.Stop();
    }

    [Fact]
    public async Task WhenStopped_ThenAWaitingRequestIsCancelled()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories(settle: false);
        var owner = new OwnerSubject(_context);
        var request = dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);

        // Act
        dataDirectories.Stop();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.Null(owner.DataDirectoryId);
        Assert.Empty(GetSubjectFolders());
    }

    [Fact]
    public async Task WhenTheOwnerHasNoId_ThenAnIdIsAssignedSavedAndItsFolderCreated()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var owner = new OwnerSubject(_context);
        var writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _writer.Gate = writeGate.Task;

        // Act
        var request = dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _writer.Subjects.Count == 1);
        var completedBeforeTheWrite = request.IsCompleted;
        writeGate.SetResult();
        var result = await request.WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(completedBeforeTheWrite);
        Assert.NotNull(owner.DataDirectoryId);
        Assert.Matches("^[0-9a-f]{32}$", owner.DataDirectoryId);
        Assert.Same(owner, Assert.Single(_writer.Subjects));
        Assert.Equal(Path.Combine(_dataDirectory, "Subjects", owner.DataDirectoryId), result);
        Assert.True(Directory.Exists(result));
    }

    [Fact]
    public async Task WhenTheOwnerHasAnId_ThenNothingIsWritten()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var id = Guid.NewGuid().ToString("N");
        var owner = new OwnerSubject(_context) { DataDirectoryId = id };

        // Act
        var result = await dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);

        // Assert
        Assert.Empty(_writer.Subjects);
        Assert.Equal(id, owner.DataDirectoryId);
        Assert.Equal(Path.Combine(_dataDirectory, "Subjects", id), result);
        Assert.True(Directory.Exists(result));
    }

    [Fact]
    public async Task WhenTheIdCannotBeSaved_ThenTheRequestThrowsAndTheIdIsCleared()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var owner = new OwnerSubject(_context);
        _writer.Result = false;

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None));
        Assert.Null(owner.DataDirectoryId);
        Assert.Empty(GetSubjectFolders());

        _writer.Result = true;
        var result = await dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);
        Assert.NotNull(owner.DataDirectoryId);
        Assert.True(Directory.Exists(result));
    }

    [Fact]
    public async Task WhenThereIsNoConfigurationWriter_ThenTheRequestThrows()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories(getConfigurationWriter: _ => null);
        var owner = new OwnerSubject(_context);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None));
        Assert.Null(owner.DataDirectoryId);
        Assert.Empty(GetSubjectFolders());
    }

    [Fact]
    public async Task WhenTwoRequestsOfOneOwnerRunConcurrently_ThenOneIdIsAssigned()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var owner = new OwnerSubject(_context);
        var writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _writer.Gate = writeGate.Task;

        // Act
        var first = dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);
        var second = dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);
        await AsyncTestHelpers.WaitUntilAsync(() => _writer.Subjects.Count == 1);
        var secondCompletedBeforeTheWrite = second.IsCompleted;
        writeGate.SetResult();
        var results = await Task.WhenAll(first, second).WaitAsync(TestTimeouts.Default);

        // Assert
        Assert.False(secondCompletedBeforeTheWrite);
        Assert.Equal(results[0], results[1]);
        Assert.Single(_writer.Subjects);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenARequestIsCancelledWhileTheIdIsWritten_ThenItReturnsAtOnceAndTheWriteDecidesTheId(bool isWritten)
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var owner = new OwnerSubject(_context);
        var writeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _writer.Gate = writeGate.Task;
        _writer.IgnoresCancellation = true;
        _writer.Result = isWritten;
        using var cancellation = new CancellationTokenSource();
        var request = dataDirectories.GetDataDirectoryAsync(owner, cancellation.Token);
        await AsyncTestHelpers.WaitUntilAsync(() => _writer.Subjects.Count == 1);

        // Act
        await cancellation.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TestTimeouts.Default));
        var assignedId = owner.DataDirectoryId;
        Assert.NotNull(assignedId);

        // A later request waits for the pending write rather than returning an id that is not saved.
        var later = dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);
        Assert.False(later.IsCompleted);

        _writer.Result = true;
        writeGate.SetResult();
        var result = await later.WaitAsync(TestTimeouts.Default);
        Assert.Equal(Path.Combine(_dataDirectory, "Subjects", owner.DataDirectoryId!), result);
        Assert.Equal(isWritten, assignedId == owner.DataDirectoryId);
        Assert.Equal(isWritten ? 1 : 2, _writer.Subjects.Count);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("ABCDEF0123456789ABCDEF0123456789")]
    [InlineData("")]
    [InlineData("0123456789abcdef0123456789abcde")]
    public async Task WhenTheIdIsInvalid_ThenTheRequestThrows(string id)
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var owner = new OwnerSubject(_context) { DataDirectoryId = id };

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None));
        Assert.Empty(_writer.Subjects);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_dataDirectory));
    }

    [Fact]
    public async Task WhenTheOwnerTypeHasRecreateOnChangeProperties_ThenTheRequestThrows()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var owner = new RecreatingOwnerSubject(_context);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<NotSupportedException>(() => dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None));
        Assert.Contains(typeof(RecreatingOwnerSubject).FullName!, exception.Message);
        Assert.Null(owner.DataDirectoryId);
        Assert.Empty(_writer.Subjects);
    }

    [Fact]
    public async Task WhenTheIdPropertyIsNotConfiguration_ThenTheRequestThrows()
    {
        // Arrange
        var dataDirectories = CreateDataDirectories();
        var owner = new OwnerWithoutConfigurationSubject(_context);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None));
        Assert.Null(owner.DataDirectoryId);
        Assert.Empty(_writer.Subjects);
    }

    private SubjectDataDirectories CreateDataDirectories(
        bool settle = true,
        Func<IInterceptorSubject, IConfigurationWriter?>? getConfigurationWriter = null)
    {
        if (settle)
        {
            _settled.TrySetResult(new ParentSubject(_context));
        }

        return new SubjectDataDirectories(
            _dataDirectory,
            cancellationToken => _settled.Task.WaitAsync(cancellationToken),
            getConfigurationWriter ?? (_ => _writer),
            (_, _) => Task.CompletedTask,
            TimeProvider.System,
            NullLogger<SubjectDataDirectories>.Instance);
    }

    private IEnumerable<string> GetSubjectFolders()
    {
        var subjectsDirectory = Path.Combine(_dataDirectory, "Subjects");
        return Directory.Exists(subjectsDirectory) ? Directory.EnumerateDirectories(subjectsDirectory) : [];
    }

    public void Dispose()
    {
        Directory.Delete(_dataDirectory, recursive: true);
    }
}
