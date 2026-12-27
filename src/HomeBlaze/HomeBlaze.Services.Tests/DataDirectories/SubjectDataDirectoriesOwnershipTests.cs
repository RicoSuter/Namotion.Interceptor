using System.Collections.Concurrent;
using HomeBlaze.Abstractions;
using HomeBlaze.Services.DataDirectories;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Services.Tests.DataDirectories;

public class SubjectDataDirectoriesOwnershipTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), $"homeblaze-data-{Guid.NewGuid():N}");
    private readonly IInterceptorSubjectContext _context = InterceptorSubjectContext.Create().WithRegistry();
    private readonly ParentSubject _root;
    private readonly SubjectPathResolver _pathResolver;
    private readonly RecordingConfigurationWriter _writer = new();
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly RecordingLogger<SubjectDataDirectories> _logger = new();
    private readonly ConcurrentQueue<IInterceptorSubject> _stopRequests = new();
    private readonly ConcurrentDictionary<IInterceptorSubject, TaskCompletionSource> _stops = new(ReferenceEqualityComparer.Instance);
    private readonly TaskCompletionSource<IInterceptorSubject> _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SubjectDataDirectories _dataDirectories;

    public SubjectDataDirectoriesOwnershipTests()
    {
        Directory.CreateDirectory(_dataDirectory);

        _root = new ParentSubject(_context);
        _pathResolver = new SubjectPathResolver(_context, () => _root);
        _context.AddService<ISubjectPathResolver>(_pathResolver);

        _dataDirectories = new SubjectDataDirectories(
            _dataDirectory,
            cancellationToken => _settled.Task.WaitAsync(cancellationToken),
            _ => _writer,
            (subject, cancellationToken) =>
            {
                _stopRequests.Enqueue(subject);
                return GetStop(subject).Task.WaitAsync(cancellationToken);
            },
            _timeProvider,
            _logger);
        _context.AddService(_dataDirectories);
    }

    [Fact]
    public async Task WhenTheOwnerRequestsAgain_ThenItGetsTheSameFolderAtOnce()
    {
        // Arrange
        Settle();
        var owner = AddOwner("owner", NewId());
        var first = await RequestAsync(owner);

        // Act
        var second = _dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None);

        // Assert
        Assert.True(second.IsCompletedSuccessfully);
        Assert.Equal(first, await second);
    }

    [Fact]
    public async Task WhenAnOwnerIsReloaded_ThenTheNewInstanceGetsTheFolderOnlyAfterTheOldOneStopped()
    {
        // Arrange
        Settle();
        var id = NewId();
        var oldOwner = AddOwner("old", id);
        var directory = await RequestAsync(oldOwner);
        var newOwner = AddOwner("new", id);
        var request = _dataDirectories.GetDataDirectoryAsync(newOwner, CancellationToken.None);
        var completedBeforeTheDetach = request.IsCompleted;

        // Act
        RemoveChild("old");
        await AsyncTestHelpers.WaitUntilAsync(() => _stopRequests.Contains(oldOwner));
        var completedBeforeTheStop = request.IsCompleted;
        GetStop(oldOwner).SetResult();

        // Assert
        Assert.False(completedBeforeTheDetach);
        Assert.False(completedBeforeTheStop);
        Assert.Equal(directory, await request.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheOldOwnersStopThrows_ThenTheFolderIsHandedOver()
    {
        // Arrange
        Settle();
        var id = NewId();
        var oldOwner = AddOwner("old", id);
        var directory = await RequestAsync(oldOwner);
        var newOwner = AddOwner("new", id);
        var request = _dataDirectories.GetDataDirectoryAsync(newOwner, CancellationToken.None);

        // Act
        RemoveChild("old");
        await AsyncTestHelpers.WaitUntilAsync(() => _stopRequests.Contains(oldOwner));
        GetStop(oldOwner).SetException(new InvalidOperationException("The stop failed."));

        // Assert
        Assert.Equal(directory, await request.WaitAsync(TestTimeouts.Default));
    }

    [Fact]
    public async Task WhenTheOldOwnerDoesNotStop_ThenAWarningIsLoggedEveryTenSeconds()
    {
        // Arrange
        Settle();
        var id = NewId();
        var oldOwner = AddOwner("old", id);
        await RequestAsync(oldOwner);
        var oldPath = _pathResolver.GetPath(oldOwner, PathStyle.Canonical)!;
        var newOwner = AddOwner("new", id);
        var newPath = _pathResolver.GetPath(newOwner, PathStyle.Canonical)!;
        var request = _dataDirectories.GetDataDirectoryAsync(newOwner, CancellationToken.None);
        RemoveChild("old");
        await AsyncTestHelpers.WaitUntilAsync(() => _stopRequests.Contains(oldOwner));

        // Act
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Warnings.Count >= 1);
        var warningsAfterTenSeconds = _logger.Warnings;
        _timeProvider.Advance(TimeSpan.FromSeconds(10));
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Warnings.Count >= 2);

        // Assert
        var warning = Assert.Single(warningsAfterTenSeconds);
        Assert.Contains(newPath, warning);
        Assert.Contains($"waiting for {oldPath} to release data folder {id}", warning);
        Assert.Contains("remove dataDirectoryId from it and restart", warning);
        Assert.Equal(2, _logger.Warnings.Count);
        Assert.False(request.IsCompleted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhenTwoAttachedOwnersShareAnIdAtStartup_ThenBothRequestsThrow(bool originalRequestsFirst)
    {
        // Arrange
        var id = NewId();
        var original = AddOwner("original", id);
        var copy = AddOwner("copy", id);
        var originalPath = _pathResolver.GetPath(original, PathStyle.Canonical)!;
        var copyPath = _pathResolver.GetPath(copy, PathStyle.Canonical)!;
        var (first, second) = originalRequestsFirst ? (original, copy) : (copy, original);
        Settle();

        // Act
        var firstException = await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAsync(first));
        var secondException = await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAsync(second));

        // Assert
        foreach (var exception in new[] { firstException, secondException })
        {
            Assert.Contains(id, exception.Message);
            Assert.Contains(originalPath, exception.Message);
            Assert.Contains(copyPath, exception.Message);
            Assert.Contains("remove dataDirectoryId from the copied file and restart", exception.Message, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Empty(GetSubjectFolders());
    }

    [Fact]
    public async Task WhenTheCopyOfAStartupDuplicateIsRemoved_ThenTheOriginalsRequestStillThrows()
    {
        // Arrange
        var id = NewId();
        var original = AddOwner("original", id);
        AddOwner("copy", id);
        Settle();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAsync(original));

        // Act
        RemoveChild("copy");

        // Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAsync(original));
    }

    [Fact]
    public async Task WhenADuplicateIsAddedWhileRunning_ThenItWaitsAndTheOwnerKeepsItsFolder()
    {
        // Arrange
        Settle();
        var id = NewId();
        var original = AddOwner("original", id);
        var directory = await RequestAsync(original);

        // Act
        var copy = AddOwner("copy", id);
        var request = _dataDirectories.GetDataDirectoryAsync(copy, CancellationToken.None);
        var directoryAgain = await RequestAsync(original);

        // Assert
        Assert.Equal(directory, directoryAgain);
        Assert.False(request.IsCompleted);
        Assert.Empty(_stopRequests);
    }

    [Fact]
    public async Task WhenTheGraphSettledBeforeAnyRequest_ThenACopyAddedLaterWaitsInsteadOfThrowing()
    {
        // Arrange
        var id = NewId();
        var original = AddOwner("original", id);
        Settle();

        // Settled already, so the settling runs to its end within the call.
        _dataDirectories.StartSettling();

        // Act
        var copy = AddOwner("copy", id);
        var directory = await RequestAsync(original);
        var request = _dataDirectories.GetDataDirectoryAsync(copy, CancellationToken.None);

        // Assert
        Assert.True(Directory.Exists(directory));
        Assert.False(request.IsCompleted);
    }

    [Fact]
    public async Task WhenTheHostStopsWhileARequestWaits_ThenTheRequestIsCanceledAndNothingIsDeleted()
    {
        // Arrange
        Settle();
        var id = NewId();
        var original = AddOwner("original", id);
        var directory = await RequestAsync(original);
        var file = Path.Combine(directory, "state.json");
        await File.WriteAllTextAsync(file, "{}");
        var copy = AddOwner("copy", id);
        var request = _dataDirectories.GetDataDirectoryAsync(copy, CancellationToken.None);
        RemoveChild("original");
        await AsyncTestHelpers.WaitUntilAsync(() => _stopRequests.Contains(original));

        // Act
        _dataDirectories.Stop();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(TestTimeouts.Default));
        Assert.True(File.Exists(file));
    }

    [Fact]
    public async Task WhenANonOwnerIsDetached_ThenNothingIsReleased()
    {
        // Arrange
        Settle();
        var id = NewId();
        var original = AddOwner("original", id);
        await RequestAsync(original);
        var waiting = AddOwner("waiting", id);
        var request = _dataDirectories.GetDataDirectoryAsync(waiting, CancellationToken.None);
        AddOwner("bystander", id);

        // Act
        RemoveChild("bystander");

        // Assert
        Assert.Empty(_stopRequests);
        Assert.False(request.IsCompleted);
    }

    [Fact]
    public async Task WhenAWaitingOwnerIsDetachedBeforeItGetsTheFolder_ThenItReleasesTheFolderAfterItStopped()
    {
        // Arrange
        Settle();
        var id = NewId();
        var original = AddOwner("original", id);
        await RequestAsync(original);
        var detached = AddOwner("detached", id);
        var detachedRequest = _dataDirectories.GetDataDirectoryAsync(detached, CancellationToken.None);
        RemoveChild("detached");

        // Act
        RemoveChild("original");
        GetStop(original).SetResult();
        await detachedRequest.WaitAsync(TestTimeouts.Default);
        await AsyncTestHelpers.WaitUntilAsync(() => _stopRequests.Contains(detached));
        var next = AddOwner("next", id);
        var nextRequest = _dataDirectories.GetDataDirectoryAsync(next, CancellationToken.None);
        var nextCompletedBeforeTheDetachedOneStopped = nextRequest.IsCompleted;
        GetStop(detached).SetResult();

        // Assert
        Assert.False(nextCompletedBeforeTheDetachedOneStopped);
        await nextRequest.WaitAsync(TestTimeouts.Default);
    }

    [Fact]
    public async Task WhenNoOtherAttachedOwnerDeclaresTheId_ThenTheFolderIsDeletable()
    {
        // Arrange
        Settle();
        var owner = AddOwner("owner", NewId());
        await RequestAsync(owner);

        // Act
        RemoveChild("owner");
        var isDeletable = _dataDirectories.IsDeletable(owner);

        // Assert
        Assert.True(isDeletable);
    }

    [Fact]
    public async Task WhenAnotherAttachedOwnerDeclaresTheId_ThenTheFolderIsNotDeletable()
    {
        // Arrange
        Settle();
        var id = NewId();
        var original = AddOwner("original", id);
        await RequestAsync(original);
        var copy = AddOwner("copy", id);

        // Act
        RemoveChild("copy");
        var isDeletable = _dataDirectories.IsDeletable(copy);

        // Assert
        Assert.False(isDeletable);
    }

    [Fact]
    public async Task WhenTheIdIsAStartupDuplicate_ThenTheFolderIsNotDeletable()
    {
        // Arrange
        var id = NewId();
        AddOwner("original", id);
        var copy = AddOwner("copy", id);
        Settle();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RequestAsync(copy));

        // Act
        RemoveChild("original");
        var isDeletable = _dataDirectories.IsDeletable(copy);

        // Assert
        Assert.False(isDeletable);
    }

    [Fact]
    public void WhenTheGraphHasNotSettled_ThenNoFolderIsDeletable()
    {
        // Arrange
        var owner = AddOwner("owner", NewId());

        // Act
        var isDeletable = _dataDirectories.IsDeletable(owner);

        // Assert
        Assert.False(isDeletable);
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private void Settle() => _settled.TrySetResult(_root);

    private Task<string> RequestAsync(OwnerSubject owner) =>
        _dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None).WaitAsync(TestTimeouts.Default);

    private TaskCompletionSource GetStop(IInterceptorSubject subject) =>
        _stops.GetOrAdd(subject, static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    private OwnerSubject AddOwner(string name, string id)
    {
        var owner = new OwnerSubject { DataDirectoryId = id };
        _root.Children = new Dictionary<string, IInterceptorSubject>(_root.Children) { [name] = owner };
        return owner;
    }

    private void RemoveChild(string name)
    {
        var children = new Dictionary<string, IInterceptorSubject>(_root.Children);
        children.Remove(name);
        _root.Children = children;
    }

    private IEnumerable<string> GetSubjectFolders()
    {
        var subjectsDirectory = Path.Combine(_dataDirectory, "Subjects");
        return Directory.Exists(subjectsDirectory) ? Directory.EnumerateDirectories(subjectsDirectory) : [];
    }

    public void Dispose()
    {
        _dataDirectories.Stop();
        Directory.Delete(_dataDirectory, recursive: true);
    }
}
