using HomeBlaze.Abstractions;

namespace HomeBlaze.History.Sqlite.Tests;

/// <summary>
/// Hands out <c>Subjects/&lt;id&gt;/</c> at once, assigning an id to an owner without one, and counts the requests.
/// </summary>
internal sealed class TestSubjectDataDirectories(string dataDirectory) : ISubjectDataDirectoryProvider
{
    public const string DataDirectoryId = "0123456789abcdef0123456789abcdef";

    private int _requestCount;

    public int RequestCount => Volatile.Read(ref _requestCount);

    public Exception? Failure { get; init; }

    public Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        if (Failure is not null)
        {
            return Task.FromException<string>(Failure);
        }

        owner.DataDirectoryId ??= DataDirectoryId;
        var directory = Path.Combine(dataDirectory, "Subjects", owner.DataDirectoryId);
        Directory.CreateDirectory(directory);
        return Task.FromResult(directory);
    }
}
