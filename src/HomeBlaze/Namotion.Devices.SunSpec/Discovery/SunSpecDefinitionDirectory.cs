using Microsoft.Extensions.Logging;
using Namotion.Devices.SunSpec.Definitions;

namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// Loads user-supplied SunSpec model definitions for models without a generated class. Not thread-safe.
/// </summary>
internal sealed class SunSpecDefinitionDirectory
{
    private readonly SunSpecDefinitionFiles<SunSpecModelDefinition> _files = new(SunSpecDefinitions.Parse);

    /// <summary>
    /// Loads every <c>*.json</c> file of <paramref name="directory"/>. Invalid or unreadable files, files for models with
    /// a generated class and duplicates are logged and ignored; a missing folder yields no definitions. A file whose
    /// content did not change since the previous load yields the same definition instance.
    /// </summary>
    public IReadOnlyDictionary<int, SunSpecModelDefinition> Load(string? directory, Func<int, bool> hasGeneratedClass, ILogger logger)
    {
        var definitions = new Dictionary<int, SunSpecModelDefinition>();
        var files = _files.Load(directory, (file, exception) =>
        {
            if (file is null)
            {
                logger.LogWarning(exception, "Cannot list the SunSpec model definitions in {Directory}.", directory);
            }
            else
            {
                logger.LogWarning(exception, "Ignoring the invalid SunSpec model definition {File}.", file);
            }
        });

        foreach (var (file, definition) in files)
        {
            if (hasGeneratedClass(definition.Id))
            {
                logger.LogWarning("Ignoring the SunSpec model definition {File}: model {ModelId} is built in.", file, definition.Id);
            }
            else if (!definitions.TryAdd(definition.Id, definition))
            {
                logger.LogWarning("Ignoring the SunSpec model definition {File}: model {ModelId} is already defined by another file.", file, definition.Id);
            }
        }

        return definitions;
    }
}
