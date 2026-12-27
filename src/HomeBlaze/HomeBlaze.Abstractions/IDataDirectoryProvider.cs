namespace HomeBlaze.Abstractions;

/// <summary>
/// Provides the instance data directory: the folder that contains the root configuration file.
/// For resolving user-configured relative paths; subjects keep their own data with <see cref="IDataDirectoryOwner"/>.
/// </summary>
public interface IDataDirectoryProvider
{
    /// <summary>
    /// Gets the full path of the instance data directory.
    /// </summary>
    string DataDirectory { get; }
}
