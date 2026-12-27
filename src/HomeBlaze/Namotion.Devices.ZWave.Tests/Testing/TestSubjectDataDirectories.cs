using HomeBlaze.Abstractions;

namespace Namotion.Devices.ZWave.Tests.Testing;

/// <summary>
/// Hands out <c>Subjects/&lt;id&gt;/</c> at once, assigning <see cref="DataDirectoryId"/> to an owner without one; with
/// <paramref name="neverCompletes"/>, a request ends only by its cancellation.
/// </summary>
internal sealed class TestSubjectDataDirectories(string dataDirectory, bool neverCompletes = false) : ISubjectDataDirectoryProvider
{
    public const string DataDirectoryId = "0123456789abcdef0123456789abcdef";

    /// <summary>Gets a task that completes when the first request starts.</summary>
    public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        Requested.TrySetResult();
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
