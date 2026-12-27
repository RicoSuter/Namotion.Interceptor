namespace HomeBlaze.Services.DataDirectories;

/// <summary>
/// Creates and checks the ids of subject data folders: 32 lowercase hexadecimal digits, a GUID in <c>N</c> format.
/// </summary>
internal static class DataDirectoryIds
{
    private const int Length = 32;

    /// <summary>Creates a new id.</summary>
    public static string Create() => Guid.NewGuid().ToString("N");

    /// <summary>Gets whether <paramref name="id"/> is 32 lowercase hexadecimal digits, so it names a folder directly in <c>Subjects/</c>.</summary>
    public static bool IsValid(string id)
    {
        if (id.Length != Length)
        {
            return false;
        }

        foreach (var character in id)
        {
            if (character is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        return true;
    }
}
