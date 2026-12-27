using HomeBlaze.Abstractions;

namespace Namotion.Devices.UniFi.Tests.Testing;

/// <summary>
/// Hands out <c>Subjects/&lt;id&gt;/</c> folders below a data directory, without the settling and ownership of the host.
/// </summary>
internal sealed class TestSubjectDataDirectories(string dataDirectory) : ISubjectDataDirectoryProvider
{
    public const string DataDirectoryId = "0123456789abcdef0123456789abcdef";

    private volatile Exception? _failure;
    private int _requestCount;

    /// <summary>The exception that every request throws, or null to hand out the folders.</summary>
    public Exception? Failure
    {
        get => _failure;
        set => _failure = value;
    }

    public int RequestCount => Volatile.Read(ref _requestCount);

    public static string GetDirectory(string dataDirectory) => Path.Combine(dataDirectory, "Subjects", DataDirectoryId);

    public Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        if (_failure is { } failure)
        {
            return Task.FromException<string>(failure);
        }

        owner.DataDirectoryId ??= DataDirectoryId;
        var directory = Path.Combine(dataDirectory, "Subjects", owner.DataDirectoryId);
        Directory.CreateDirectory(directory);
        return Task.FromResult(directory);
    }
}
