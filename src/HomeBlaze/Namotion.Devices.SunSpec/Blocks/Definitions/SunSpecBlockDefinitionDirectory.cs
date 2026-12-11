using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// Loads the block definitions: the built-in ones, replaced by user files with the same name. Not thread-safe.
/// </summary>
internal sealed class SunSpecBlockDefinitionDirectory
{
    // An unchanged file yields the same instance, which keeps the block subjects created from it.
    private Dictionary<string, SunSpecBlockDefinition> _definitionsByContent = new(StringComparer.Ordinal);

    /// <summary>
    /// Loads every <c>*.json</c> file of <paramref name="directory"/> in file name order. Invalid files and second
    /// files with a name already loaded from the folder are logged and ignored, and named in <paramref name="error"/>,
    /// as is a folder that cannot be listed; a missing folder yields the built-ins.
    /// </summary>
    /// <param name="directory">The folder of user definitions, or <c>null</c> for none.</param>
    /// <param name="logger">Logs the ignored files.</param>
    /// <param name="error">The ignored files and why, or <c>null</c> when every file loaded.</param>
    public IReadOnlyDictionary<string, SunSpecBlockDefinition> Load(string? directory, ILogger logger, out string? error)
    {
        var definitions = new Dictionary<string, SunSpecBlockDefinition>(SunSpecBlockDefinitions.GetBuiltIn(), StringComparer.Ordinal);
        var userNames = new HashSet<string>(StringComparer.Ordinal);
        var definitionsByContent = new Dictionary<string, SunSpecBlockDefinition>(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var file in GetFiles(directory, errors, logger))
        {
            if (TryLoad(file, definitionsByContent, errors, logger) is not { } definition)
            {
                continue;
            }

            if (!userNames.Add(definition.Name))
            {
                logger.LogWarning("Ignoring the SunSpec block definition {File}: block {Name} is already defined by another file.", file, definition.Name);
                errors.Add($"Block definition file {Path.GetFileName(file)} defines block {definition.Name}, which another file already defines");
                continue;
            }

            if (definitions.ContainsKey(definition.Name))
            {
                logger.LogInformation("The SunSpec block definition {File} replaces the built-in block {Name}.", file, definition.Name);
            }

            definitions[definition.Name] = definition;
        }

        _definitionsByContent = definitionsByContent;
        error = errors.Count == 0 ? null : string.Join("; ", errors);
        return definitions;
    }

    private static string[] GetFiles(string? directory, List<string> errors, ILogger logger)
    {
        if (directory is null || !Directory.Exists(directory))
        {
            return [];
        }

        try
        {
            var files = Directory.GetFiles(directory, "*.json");
            Array.Sort(files, StringComparer.Ordinal);
            return files;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Cannot list the SunSpec block definitions in {Directory}.", directory);
            errors.Add($"Block definitions folder {directory} cannot be listed: {exception.Message}");
            return [];
        }
    }

    private SunSpecBlockDefinition? TryLoad(string file, Dictionary<string, SunSpecBlockDefinition> definitionsByContent, List<string> errors, ILogger logger)
    {
        try
        {
            var content = File.ReadAllText(file);
            if (!definitionsByContent.TryGetValue(content, out var definition) &&
                !_definitionsByContent.TryGetValue(content, out definition))
            {
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
                definition = SunSpecBlockDefinitions.Parse(stream);
            }

            definitionsByContent[content] = definition;
            return definition;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Ignoring the invalid SunSpec block definition {File}.", file);
            errors.Add($"Block definition file {Path.GetFileName(file)} is invalid: {exception.Message}");
            return null;
        }
    }
}
