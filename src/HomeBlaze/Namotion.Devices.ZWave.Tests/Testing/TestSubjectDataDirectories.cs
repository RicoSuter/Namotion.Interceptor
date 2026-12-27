using HomeBlaze.Abstractions;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>
/// Hands out <c>Subjects/&lt;id&gt;/</c> at once, assigning <see cref="DataDirectoryId"/> to an owner without one; with
/// <paramref name="neverCompletes"/>, a request ends only by its cancellation, and with <see cref="Failure"/> set, it throws.
/// </summary>
internal sealed class TestSubjectDataDirectories(string dataDirectory, bool neverCompletes = false) : ISubjectDataDirectoryProvider
{
    public const string DataDirectoryId = "0123456789abcdef0123456789abcdef";

    private volatile Exception? _failure;

    /// <summary>Gets a task that completes when the first request starts.</summary>
    public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets or sets the exception that every request throws, or null to hand out the folders.</summary>
    public Exception? Failure
    {
        get => _failure;
        set => _failure = value;
    }

    public async Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        Requested.TrySetResult();
        if (_failure is { } failure)
        {
            throw failure;
        }

        if (neverCompletes)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        owner.DataDirectoryId ??= DataDirectoryId;
        var directory = Path.Combine(dataDirectory, "Subjects", owner.DataDirectoryId);
        Directory.CreateDirectory(directory);
        return directory;
    }
}
