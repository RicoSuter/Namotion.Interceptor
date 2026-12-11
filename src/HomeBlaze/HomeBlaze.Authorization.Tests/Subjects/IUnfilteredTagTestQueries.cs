using HomeBlaze.Abstractions.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

/// <summary>
/// A query marked unfiltered, which <see cref="TagTestSubject"/> implements as an operation.
/// </summary>
public interface IUnfilteredTagTestQueries
{
    [Query(IsUnfiltered = true)]
    Task ExportAsync();
}
