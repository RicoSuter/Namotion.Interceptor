using HomeBlaze.Abstractions;

namespace HomeBlaze.OpcUa.Tests.Models;

/// <summary>
/// Hands out <c>Subjects/&lt;id&gt;/</c> in the data directory, assigning a new id to an owner without one, and
/// counts the requests. With <paramref name="neverCompletes"/> a request ends only by its cancellation.
/// </summary>
internal sealed class TestSubjectDataDirectories(string dataDirectory, bool neverCompletes = false) : ISubjectDataDirectoryProvider
{
    private int _requestCount;

    public int RequestCount => Volatile.Read(ref _requestCount);

    public Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        if (neverCompletes)
        {
            return new TaskCompletionSource<string>().Task.WaitAsync(cancellationToken);
        }

        owner.DataDirectoryId ??= Guid.NewGuid().ToString("N");
        return Task.FromResult(Path.Combine(dataDirectory, "Subjects", owner.DataDirectoryId));
    }
}
