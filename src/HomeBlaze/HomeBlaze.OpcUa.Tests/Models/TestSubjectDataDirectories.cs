using HomeBlaze.Abstractions;

namespace HomeBlaze.OpcUa.Tests.Models;

/// <summary>
/// Hands out <c>Subjects/&lt;id&gt;/</c> in the data directory at once, assigning a new id to an owner without one.
/// </summary>
internal sealed class TestSubjectDataDirectories(string dataDirectory) : ISubjectDataDirectoryProvider
{
    public Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        owner.DataDirectoryId ??= Guid.NewGuid().ToString("N");
        return Task.FromResult(Path.Combine(dataDirectory, "Subjects", owner.DataDirectoryId));
    }
}
