using System.Text.Json;
using System.Text.Json.Nodes;

namespace Namotion.ZWave.Generator.DeviceDatabase;

/// <summary>
/// Reads zwave-js device files and resolves their "$import" references.
/// </summary>
internal sealed class DeviceFileReader(string devicesDirectory)
{
    private const string ImportProperty = "$import";
    private const int MaximumImportDepth = 16;

    /// <summary>The options for the zwave-js config files, which have comments and trailing commas; a duplicate property is an error.</summary>
    public static readonly JsonDocumentOptions Options = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, AllowDuplicateProperties = false };

    private readonly Dictionary<string, JsonNode> _files = new(StringComparer.Ordinal);

    /// <summary>
    /// Reads a file with only the given top-level properties and resolves every import in them, recursively. Imports
    /// in other properties are not resolved, so their selectors (such as "#paramInformation/10") need no support.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not valid JSON, or an import is no string, no valid path, missing or cyclic.</exception>
    public JsonObject ReadResolved(string path, IReadOnlySet<string> properties)
        => Read(path) is JsonObject file
            ? ResolveObject(file, path, depth: 0, properties)
            : throw new InvalidDataException($"{Relative(path)} is not a JSON object.");

    /// <summary>The path relative to the devices directory, with forward slashes.</summary>
    public string Relative(string path) => Path.GetRelativePath(devicesDirectory, path).Replace('\\', '/');

    private JsonNode Read(string path)
    {
        if (!_files.TryGetValue(path, out var node))
        {
            try
            {
                node = JsonNode.Parse(File.ReadAllText(path), documentOptions: Options) ?? throw new InvalidDataException($"{Relative(path)} is empty.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException($"{Relative(path)} is not valid JSON: {exception.Message}", exception);
            }

            _files[path] = node;
        }

        return node;
    }

    // Returns a new tree, so the cached files are never changed or attached to a second parent.
    private JsonNode? Resolve(JsonNode? node, string path, int depth)
    {
        switch (node)
        {
            case JsonObject jsonObject:
                return ResolveObject(jsonObject, path, depth);
            case JsonArray array:
                var resolved = new JsonArray();
                foreach (var item in array)
                {
                    resolved.Add(Resolve(item, path, depth));
                }

                return resolved;
            default:
                return node?.DeepClone();
        }
    }

    // The import takes the place of "$import" in the object, as in zwave-js: a property before it is overridden by the
    // imported one, a property after it overrides the imported one.
    private JsonObject ResolveObject(JsonObject jsonObject, string path, int depth, IReadOnlySet<string>? properties = null)
    {
        var result = new JsonObject();
        foreach (var (name, value) in jsonObject)
        {
            if (name == ImportProperty)
            {
                var imported = ResolveImport(value, path, depth, properties);
                var importedProperties = imported.ToArray();
                // Clear detaches the values from the resolved import, so they can move into the result without a copy.
                imported.Clear();
                foreach (var (importedName, importedValue) in importedProperties)
                {
                    result[importedName] = importedValue;
                }
            }
            else if (properties is null || properties.Contains(name))
            {
                result[name] = Resolve(value, path, depth);
            }
        }

        return result;
    }

    private JsonObject ResolveImport(JsonNode? import, string path, int depth, IReadOnlySet<string>? properties)
    {
        if (depth >= MaximumImportDepth)
        {
            throw new InvalidDataException($"{Relative(path)} has an import cycle at '{import}'.");
        }

        var reference = import is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : throw new InvalidDataException($"{Relative(path)} has an import that is no string.");
        var (targetPath, target) = Find(reference, path);
        return ResolveObject(target, targetPath, depth + 1, properties);
    }

    private (string Path, JsonObject Target) Find(string reference, string importingPath)
    {
        var separator = reference.IndexOf('#');
        var filePart = separator < 0 ? reference : reference[..separator];
        var key = separator < 0 ? null : reference[(separator + 1)..];
        string targetPath;
        try
        {
            targetPath = ResolvePath(filePart, importingPath);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidDataException($"{Relative(importingPath)} imports '{reference}', which is no valid path.", exception);
        }

        if (!File.Exists(targetPath))
        {
            throw new InvalidDataException($"{Relative(importingPath)} imports '{reference}', but {Relative(targetPath)} does not exist.");
        }

        var file = Read(targetPath);
        var target = key is null ? file : file[key];
        return target is JsonObject targetObject
            ? (targetPath, targetObject)
            : throw new InvalidDataException($"{Relative(importingPath)} imports '{reference}', which is no JSON object.");
    }

    // "~/x.json" is relative to the devices directory, "x.json" to the importing file and "" is the importing file.
    private string ResolvePath(string filePart, string importingPath)
    {
        if (filePart.Length == 0)
        {
            return importingPath;
        }

        return filePart.StartsWith("~/", StringComparison.Ordinal)
            ? Path.GetFullPath(Path.Combine(devicesDirectory, filePart[2..]))
            : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(importingPath)!, filePart));
    }
}
