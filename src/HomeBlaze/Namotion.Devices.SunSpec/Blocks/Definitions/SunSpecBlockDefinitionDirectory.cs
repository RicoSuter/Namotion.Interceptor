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
    /// files with a name already loaded from the folder are logged and ignored; a missing folder yields the built-ins.
    /// </summary>
    public IReadOnlyDictionary<string, SunSpecBlockDefinition> Load(string? directory, ILogger logger)
    {
        var definitions = new Dictionary<string, SunSpecBlockDefinition>(SunSpecBlockDefinitions.GetBuiltIn(), StringComparer.Ordinal);
        var userNames = new HashSet<string>(StringComparer.Ordinal);
        var definitionsByContent = new Dictionary<string, SunSpecBlockDefinition>(StringComparer.Ordinal);
        foreach (var file in GetFiles(directory, logger))
        {
            if (TryLoad(file, definitionsByContent, logger) is not { } definition)
            {
                continue;
            }

            if (!userNames.Add(definition.Name))
            {
                logger.LogWarning("Ignoring the SunSpec block definition {File}: block {Name} is already defined by another file.", file, definition.Name);
                continue;
            }

            if (definitions.ContainsKey(definition.Name))
            {
                logger.LogInformation("The SunSpec block definition {File} replaces the built-in block {Name}.", file, definition.Name);
            }

            definitions[definition.Name] = definition;
        }

        _definitionsByContent = definitionsByContent;
        return definitions;
    }

    private static string[] GetFiles(string? directory, ILogger logger)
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
            return [];
        }
    }

    private SunSpecBlockDefinition? TryLoad(string file, Dictionary<string, SunSpecBlockDefinition> definitionsByContent, ILogger logger)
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
            return null;
        }
    }
}
