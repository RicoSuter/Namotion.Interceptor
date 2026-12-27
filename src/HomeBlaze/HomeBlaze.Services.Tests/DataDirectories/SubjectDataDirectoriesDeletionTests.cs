using System.Collections.Concurrent;
using HomeBlaze.Services.DataDirectories;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Testing;

namespace HomeBlaze.Services.Tests.DataDirectories;

public class SubjectDataDirectoriesDeletionTests : IDisposable
{
    private readonly string _dataDirectory = Path.Combine(Path.GetTempPath(), $"homeblaze-data-{Guid.NewGuid():N}");
    private readonly IInterceptorSubjectContext _context = InterceptorSubjectContext.Create().WithRegistry();
    private readonly ParentSubject _root;
    private readonly RecordingLogger<SubjectDataDirectories> _logger = new();
    private readonly ConcurrentQueue<(IInterceptorSubject Subject, TaskCompletionSource Stop)> _stopRequests = new();
    private readonly TaskCompletionSource<IInterceptorSubject> _settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SubjectDataDirectories _dataDirectories;

    public SubjectDataDirectoriesDeletionTests()
    {
        Directory.CreateDirectory(_dataDirectory);

        _root = new ParentSubject(_context);
        _dataDirectories = new SubjectDataDirectories(
            _dataDirectory,
            cancellationToken => _settled.Task.WaitAsync(cancellationToken),
            _ => new RecordingConfigurationWriter(),
            (subject, cancellationToken) =>
            {
                var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _stopRequests.Enqueue((subject, stop));
                return stop.Task.WaitAsync(cancellationToken);
            },
            new FakeTimeProvider(),
            _logger);
        _context.AddService(_dataDirectories);
        _settled.SetResult(_root);
    }

    [Fact]
    public async Task WhenAnOwnerIsDeleted_ThenItsFolderIsDeletedAfterItStopped()
    {
        // Arrange
        var owner = AddOwner("owner", NewId());
        var directory = await RequestAsync(owner);
        await File.WriteAllTextAsync(Path.Combine(directory, "state.json"), "{}");

        // Act
        RemoveChild("owner");
        _dataDirectories.DeleteWhenReleased([owner]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetStopRequests(owner).Count() >= 2);
        var existedBeforeTheStop = Directory.Exists(directory);
        CompleteStopRequests(owner);

        // Assert
        Assert.True(existedBeforeTheStop);
        await AsyncTestHelpers.WaitUntilAsync(() => !Directory.Exists(directory));
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task WhenAnOwnerIsDeletedWhileTheFlowIsSuppressed_ThenItsFolderIsDeletedAfterItStopped()
    {
        // Arrange
        var owner = AddOwner("owner", NewId());
        var directory = await RequestAsync(owner);
        RemoveChild("owner");

        // Act
        using (ExecutionContext.SuppressFlow())
        {
            _dataDirectories.DeleteWhenReleased([owner]);
        }

        await AsyncTestHelpers.WaitUntilAsync(() => GetStopRequests(owner).Count() >= 2);
        CompleteStopRequests(owner);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => !Directory.Exists(directory));
    }

    [Fact]
    public async Task WhenTheCopyOfADuplicateIsDeleted_ThenTheFolderIsKept()
    {
        // Arrange
        var id = NewId();
        var original = AddOwner("original", id);
        var directory = await RequestAsync(original);
        var copy = AddOwner("copy", id);

        // Act
        RemoveChild("copy");
        _dataDirectories.DeleteWhenReleased([copy]);
        await AsyncTestHelpers.WaitUntilAsync(() => GetStopRequests(copy).Any());
        CompleteStopRequests(copy);

        // Assert
        await AsyncTestHelpers.WaitUntilAsync(() => _logger.Entries.Any(entry => entry.Level == LogLevel.Debug && entry.Message.Contains(id)));
        Assert.True(Directory.Exists(directory));
    }

    [Fact]
    public async Task WhenTheFolderCannotBeDeleted_ThenItIsLoggedAndTheOthersAreDeleted()
    {
        // Arrange
        var lockedId = NewId();
        var locked = AddOwner("locked", lockedId);
        var lockedDirectory = await RequestAsync(locked);
        var other = AddOwner("other", NewId());
        var otherDirectory = await RequestAsync(other);
        using var lockedFile = LockAgainstDeletion(lockedDirectory);

        try
        {
            // Act
            RemoveChild("locked");
            RemoveChild("other");
            _dataDirectories.DeleteWhenReleased([locked, other]);
            await AsyncTestHelpers.WaitUntilAsync(() => GetStopRequests(locked).Count() >= 2 && GetStopRequests(other).Count() >= 2);
            CompleteStopRequests(locked);
            CompleteStopRequests(other);

            // Assert
            await AsyncTestHelpers.WaitUntilAsync(() => !Directory.Exists(otherDirectory));
            await AsyncTestHelpers.WaitUntilAsync(() => _logger.Warnings.Any(warning => warning.Contains(lockedId)));
            Assert.True(Directory.Exists(lockedDirectory));
        }
        finally
        {
            Unlock(lockedDirectory);
        }
    }

    // A file kept open blocks the delete on Windows; elsewhere a folder without write permission does.
    private static IDisposable? LockAgainstDeletion(string directory)
    {
        var file = Path.Combine(directory, "locked.txt");
        File.WriteAllText(file, "locked");
        if (OperatingSystem.IsWindows())
        {
            return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
        }

        File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        return null;
    }

    private static void Unlock(string directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    private Task<string> RequestAsync(OwnerSubject owner) =>
        _dataDirectories.GetDataDirectoryAsync(owner, CancellationToken.None).WaitAsync(TestTimeouts.Default);

    private IEnumerable<TaskCompletionSource> GetStopRequests(IInterceptorSubject subject) =>
        _stopRequests.Where(request => ReferenceEquals(request.Subject, subject)).Select(request => request.Stop);

    private void CompleteStopRequests(IInterceptorSubject subject)
    {
        foreach (var stop in GetStopRequests(subject))
        {
            stop.TrySetResult();
        }
    }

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

    public void Dispose()
    {
        _dataDirectories.Stop();
        Directory.Delete(_dataDirectory, recursive: true);
    }
}
