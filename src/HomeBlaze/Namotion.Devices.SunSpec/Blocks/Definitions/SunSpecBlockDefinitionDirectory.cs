using Microsoft.Extensions.Logging;
using Namotion.Devices.SunSpec.Discovery;

namespace Namotion.Devices.SunSpec.Blocks.Definitions;

/// <summary>
/// Loads the block definitions: the built-in ones, replaced by user files with the same name. Not thread-safe.
/// </summary>
internal sealed class SunSpecBlockDefinitionDirectory
{
    private readonly SunSpecDefinitionFiles<SunSpecBlockDefinition> _files = new(SunSpecBlockDefinitions.Parse);

    /// <summary>
    /// Loads every <c>*.json</c> file of <paramref name="directory"/> in file name order. Invalid files and second
    /// files with a name already loaded from the folder are logged and ignored, and named in <paramref name="error"/>,
    /// as is a folder that cannot be listed; a missing folder yields the built-ins. A file whose content did not change
    /// since the previous load yields the same definition instance.
    /// </summary>
    /// <param name="directory">The folder of user definitions, or <c>null</c> for none.</param>
    /// <param name="logger">Logs the ignored files.</param>
    /// <param name="error">The ignored files and why, or <c>null</c> when every file loaded.</param>
    public IReadOnlyDictionary<string, SunSpecBlockDefinition> Load(string? directory, ILogger logger, out string? error)
    {
        var definitions = new Dictionary<string, SunSpecBlockDefinition>(SunSpecBlockDefinitions.GetBuiltIn(), StringComparer.Ordinal);
        var userNames = new HashSet<string>(StringComparer.Ordinal);
        var errors = new List<string>();
        var files = _files.Load(directory, (file, exception) =>
        {
            if (file is null)
            {
                logger.LogWarning(exception, "Cannot list the SunSpec block definitions in {Directory}.", directory);
                errors.Add($"Block definitions folder {directory} cannot be listed: {exception.Message}");
            }
            else
            {
                logger.LogWarning(exception, "Ignoring the invalid SunSpec block definition {File}.", file);
                errors.Add($"Block definition file {Path.GetFileName(file)} is invalid: {exception.Message}");
            }
        });

        foreach (var (file, definition) in files)
        {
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

        error = errors.Count == 0 ? null : string.Join("; ", errors);
        return definitions;
    }
}
