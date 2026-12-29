using System.Text;
using System.Text.Json;

namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// Reads the <c>*.json</c> definition files of a folder. A file whose content did not change since the previous load
/// yields the same definition instance, which keeps the subjects created from it. Not thread-safe.
/// </summary>
internal sealed class SunSpecDefinitionFiles<TDefinition> where TDefinition : class
{
    private readonly Func<Stream, TDefinition> _parse;
    private Dictionary<string, TDefinition> _definitionsByContent = new(StringComparer.Ordinal);

    /// <param name="parse">Parses a file; throws <see cref="JsonException"/> or <see cref="InvalidDataException"/> for an invalid one.</param>
    public SunSpecDefinitionFiles(Func<Stream, TDefinition> parse)
    {
        _parse = parse;
    }

    /// <summary>
    /// Parses every <c>*.json</c> file of <paramref name="directory"/> in file name order; a missing folder yields none.
    /// </summary>
    /// <param name="directory">The folder, or <c>null</c> for none.</param>
    /// <param name="onError">Called with the file and the error for each file that cannot be read or parsed, and with
    /// <c>null</c> as file when the folder cannot be listed.</param>
    public List<(string File, TDefinition Definition)> Load(string? directory, Action<string?, Exception> onError)
    {
        var definitions = new List<(string File, TDefinition Definition)>();
        var definitionsByContent = new Dictionary<string, TDefinition>(StringComparer.Ordinal);
        foreach (var file in GetFiles(directory, onError))
        {
            try
            {
                var content = File.ReadAllText(file);
                if (!definitionsByContent.TryGetValue(content, out var definition) &&
                    !_definitionsByContent.TryGetValue(content, out definition))
                {
                    using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
                    definition = _parse(stream);
                }

                definitionsByContent[content] = definition;
                definitions.Add((file, definition));
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
            {
                onError(file, exception);
            }
        }

        _definitionsByContent = definitionsByContent;
        return definitions;
    }

    private static string[] GetFiles(string? directory, Action<string?, Exception> onError)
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
            onError(null, exception);
            return [];
        }
    }
}
