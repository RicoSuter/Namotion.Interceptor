using System.Text.Json;
using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// The data files of an agent: their names in the agent's data folder, and their reading and writing.
/// </summary>
internal static class AgentStorage
{
    /// <summary>The name of the timeline file.</summary>
    public const string TimelineFileName = "timeline.jsonl";

    /// <summary>The name of the memory file.</summary>
    public const string MemoryFileName = "memory.json";

    /// <summary>The name of the run statistics file.</summary>
    public const string StatsFileName = "stats.json";

    /// <summary>The name of the working directory of external processes.</summary>
    public const string WorkingDirectoryName = "workdir";

    private const string SessionPrefix = "session.";
    private const string JsonExtension = ".json";

    /// <summary>
    /// Reads a data file of an agent and parses it, or returns null when the agent has no storage, the file does not
    /// exist, or it cannot be read or parsed; read and parse failures are logged.
    /// </summary>
    /// <param name="path">The path of the file, null when the agent has no storage.</param>
    /// <param name="parse">Parses the content; may throw <see cref="JsonException"/>.</param>
    /// <param name="consequence">What happens when the file cannot be read, for the warning.</param>
    /// <param name="logger">The logger of the agent.</param>
    /// <param name="agent">The agent, named in the warning.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public static async Task<T?> TryReadJsonDataFileAsync<T>(
        string? path, Func<string, T?> parse, string consequence, ILogger logger, ITitleProvider agent, CancellationToken cancellationToken)
        where T : class
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            return parse(await File.ReadAllTextAsync(path, cancellationToken));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(exception, "The file {Path} of agent {Agent} could not be read; {Consequence}.", path, agent.Title, consequence);
            return null;
        }
    }

    /// <summary>
    /// Writes a data file of an agent atomically, or deletes it for null content; does nothing when the agent has no
    /// storage. Write failures are logged, not thrown.
    /// </summary>
    /// <param name="path">The path of the file, null when the agent has no storage.</param>
    /// <param name="content">The content, or null to delete the file.</param>
    /// <param name="consequence">What happens when the file cannot be written, for the warning.</param>
    /// <param name="logger">The logger of the agent.</param>
    /// <param name="agent">The agent, named in the warning.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public static async Task TryWriteDataFileAsync(
        string? path, string? content, string consequence, ILogger logger, ITitleProvider agent, CancellationToken cancellationToken)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            if (content is null)
            {
                File.Delete(path);
                return;
            }

            await AtomicFile.WriteAllTextAsync(path, content, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "The file {Path} of agent {Agent} could not be written; {Consequence}.", path, agent.Title, consequence);
        }
    }

    /// <summary>The name of the session file of a session kind: lowercase letters, digits and hyphens.</summary>
    /// <exception cref="ArgumentException">The kind is empty or has other characters.</exception>
    public static string GetSessionFileName(string sessionKind)
    {
        if (!IsValidSessionKind(sessionKind))
        {
            throw new ArgumentException("A session kind has only lowercase letters, digits and hyphens.", nameof(sessionKind));
        }

        return SessionPrefix + sessionKind + JsonExtension;
    }

    /// <summary>
    /// Deletes the session files in <paramref name="directory"/> except the one of <paramref name="keptKind"/> (all
    /// when null). Returns whether a file was deleted. Failures are not thrown: a file that cannot be deleted stays,
    /// and the next call tries again.
    /// </summary>
    public static bool DeleteOtherSessionFiles(string directory, string? keptKind)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        var deletedOtherKind = false;
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, SessionPrefix + "*" + JsonExtension))
            {
                var fileName = Path.GetFileName(path);
                if (!fileName.StartsWith(SessionPrefix, StringComparison.Ordinal) ||
                    fileName.Length < SessionPrefix.Length + JsonExtension.Length)
                {
                    continue;
                }

                var kind = fileName[SessionPrefix.Length..^JsonExtension.Length];
                if (!IsValidSessionKind(kind) || kind == keptKind)
                {
                    continue;
                }

                deletedOtherKind |= TryDelete(path);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The directory went away or cannot be listed; the files that were not reached stay for the next call.
        }

        return deletedOtherKind;
    }

    private static bool IsValidSessionKind(string kind) =>
        kind.Length > 0 && kind.All(IsSessionKindCharacter);

    private static bool IsSessionKindCharacter(char character) =>
        char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-';

    private static bool TryDelete(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
