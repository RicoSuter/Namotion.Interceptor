namespace Namotion.ZWave.Tests.DeviceDatabase;

/// <summary>
/// Reads the commit a git work tree is at from its files, without starting git.
/// </summary>
internal static class GitHead
{
    private const string ReferencePrefix = "ref: ";
    private const string GitDirectoryPrefix = "gitdir: ";

    /// <summary>
    /// Gets the commit of the work tree that contains <paramref name="directory"/>, or null when there is none or its
    /// HEAD cannot be resolved. Follows a worktree's gitdir and commondir, loose references and packed-refs.
    /// </summary>
    public static string? TryReadCommit(string directory)
    {
        if (FindGitDirectory(directory) is not { } gitDirectory || !File.Exists(Path.Combine(gitDirectory, "HEAD")))
        {
            return null;
        }

        var commonDirectoryFile = Path.Combine(gitDirectory, "commondir");
        var commonDirectory = File.Exists(commonDirectoryFile)
            ? Path.GetFullPath(Path.Combine(gitDirectory, File.ReadAllText(commonDirectoryFile).Trim()))
            : gitDirectory;

        var head = File.ReadAllText(Path.Combine(gitDirectory, "HEAD")).Trim();
        if (!head.StartsWith(ReferencePrefix, StringComparison.Ordinal))
        {
            return IsCommit(head) ? head : null;
        }

        var reference = head[ReferencePrefix.Length..];
        foreach (var referenceDirectory in new[] { gitDirectory, commonDirectory })
        {
            var looseReference = Path.Combine(referenceDirectory, reference);
            if (File.Exists(looseReference))
            {
                var commit = File.ReadAllText(looseReference).Trim();
                return IsCommit(commit) ? commit : null;
            }
        }

        var packedReferences = Path.Combine(commonDirectory, "packed-refs");
        return File.Exists(packedReferences)
            ? File.ReadLines(packedReferences)
                .Select(line => line.Split(' '))
                .Where(parts => parts.Length == 2 && parts[1] == reference && IsCommit(parts[0]))
                .Select(parts => parts[0])
                .FirstOrDefault()
            : null;
    }

    private static string? FindGitDirectory(string directory)
    {
        for (var current = new DirectoryInfo(Path.GetFullPath(directory)); current is not null; current = current.Parent)
        {
            var git = Path.Combine(current.FullName, ".git");
            if (Directory.Exists(git))
            {
                return git;
            }

            if (File.Exists(git))
            {
                var content = File.ReadAllText(git).Trim();
                return content.StartsWith(GitDirectoryPrefix, StringComparison.Ordinal)
                    ? Path.GetFullPath(Path.Combine(current.FullName, content[GitDirectoryPrefix.Length..]))
                    : null;
            }
        }

        return null;
    }

    private static bool IsCommit(string text) => text.Length == 40 && text.All(char.IsAsciiHexDigit);
}
