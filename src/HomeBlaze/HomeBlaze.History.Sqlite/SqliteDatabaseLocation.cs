namespace HomeBlaze.History.Sqlite;

/// <summary>
/// Resolves the directory that holds the SQLite partition database files.
/// </summary>
internal static class SqliteDatabaseLocation
{
    /// <summary>
    /// The folder name used when no database path is configured and there is no subject folder.
    /// </summary>
    public const string DefaultFolderName = "Sqlite";

    /// <summary>
    /// Resolves the database directory. A null, empty or whitespace path gives <paramref name="subjectDirectory"/>,
    /// or a "HomeBlaze/Sqlite" folder in the local application data folder when that is null. A rooted path is
    /// returned unchanged; a relative path resolves against <paramref name="dataDirectory"/>, or against the
    /// working directory when that is null.
    /// </summary>
    public static string Resolve(string? configuredPath, string? dataDirectory, string? subjectDirectory)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return subjectDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HomeBlaze", DefaultFolderName);
        }

        var value = configuredPath.Trim();
        if (Path.IsPathRooted(value))
        {
            return value;
        }

        return dataDirectory is null ? Path.GetFullPath(value) : Path.Combine(dataDirectory, value);
    }
}
