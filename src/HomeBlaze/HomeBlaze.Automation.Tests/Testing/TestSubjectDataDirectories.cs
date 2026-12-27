using HomeBlaze.Abstractions;

namespace HomeBlaze.Automation.Tests.Testing;

/// <summary>
/// Hands out <c>Subjects/&lt;id&gt;/</c> in the data directory at once, assigning a new id to an owner without one, and
/// throws <see cref="Failure"/> instead while it is set. Keeps no owners, so it never waits.
/// </summary>
internal sealed class TestSubjectDataDirectories(string dataDirectory) : ISubjectDataDirectoryProvider
{
    private volatile Exception? _failure;

    /// <summary>The exception that every request throws, or null to hand out the folders.</summary>
    public Exception? Failure
    {
        get => _failure;
        set => _failure = value;
    }

    public Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        if (_failure is { } failure)
        {
            return Task.FromException<string>(failure);
        }

        owner.DataDirectoryId ??= Guid.NewGuid().ToString("N");
        var directory = Path.Combine(dataDirectory, "Subjects", owner.DataDirectoryId);
        Directory.CreateDirectory(directory);
        return Task.FromResult(directory);
    }
}
