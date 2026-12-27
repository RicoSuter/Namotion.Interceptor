namespace HomeBlaze.Abstractions;

/// <summary>
/// Hands out the data folders of <see cref="IDataDirectoryOwner"/> subjects. Implemented by the host and resolved from
/// the context of the subject.
/// </summary>
public interface ISubjectDataDirectoryProvider
{
    /// <summary>
    /// Gets the full path of the owner's data folder, <c>Subjects/&lt;id&gt;/</c> in the data directory, and creates it
    /// if it does not exist. Assigns and saves <see cref="IDataDirectoryOwner.DataDirectoryId"/> when it is not set.
    /// The call may wait until the folder can be handed out to this instance.
    /// </summary>
    Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken);
}
