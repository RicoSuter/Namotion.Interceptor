namespace HomeBlaze.Abstractions;

/// <summary>
/// A subject that keeps data of its own in a folder of the data directory, <c>Subjects/&lt;id&gt;/</c>.
/// </summary>
/// <remarks>
/// Implement <see cref="DataDirectoryId"/> with a <c>[Configuration]</c> property on the subject class, since the id is
/// not saved otherwise. Get the folder with <see cref="DataDirectoryOwnerExtensions.GetDataDirectoryAsync"/>.
/// </remarks>
public interface IDataDirectoryOwner
{
    /// <summary>
    /// Gets or sets the id of the subject's data folder. Assigned by the host when the folder is first requested and
    /// saved with the configuration; a subject never sets it.
    /// </summary>
    string? DataDirectoryId { get; set; }
}
