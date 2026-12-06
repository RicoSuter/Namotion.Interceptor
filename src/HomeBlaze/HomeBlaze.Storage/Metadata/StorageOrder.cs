using System.Buffers;
using System.Text.Json;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Storage.Metadata;

/// <summary>
/// The order of the children of a folder or of the root of a storage, in the key <see cref="MetadataKeys.Order"/> of
/// its metadata.
/// </summary>
internal static class StorageOrder
{
    /// <summary>
    /// Creates metadata whose order fills the slots of <paramref name="visibleNames"/> with the given names first, then
    /// the other visible children in the order in which they are shown, and keeps every other child in its slot.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="names">Names of <paramref name="visibleNames"/>, each once.</param>
    /// <param name="visibleNames">The names of the children the caller may see, in the order in which they are shown.</param>
    public static JsonElement Create(IInterceptorSubject folder, string[] names, IReadOnlyCollection<string> visibleNames)
    {
        var namedNames = new HashSet<string>(names, StringComparer.Ordinal);
        string[] listedNames = [.. names, .. visibleNames.Where(name => !namedNames.Contains(name))];
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray(MetadataKeys.Order);
            foreach (var name in ChildOrdering.KeepHiddenPositions(ChildOrdering.GetShownNames(folder), listedNames))
            {
                writer.WriteStringValue(name);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return JsonElement.Parse(buffer.WrittenSpan);
    }

    /// <summary>
    /// Gets why the order in the values is refused, or null when the values have none or it is valid: the names of an
    /// order are children of the folder, see <see cref="GetChildren"/>, each given once, which also bounds the size of the
    /// order.
    /// </summary>
    /// <remarks>Reads the names as strings, so the values must have been accepted by <see cref="StorageMetadataWriter"/>.</remarks>
    public static string? GetError(IInterceptorSubject folder, JsonElement values, IUserPermissions? permissions)
    {
        if (!values.TryGetProperty(MetadataKeys.Order, out var order) || order.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        return GetNamesError(order.EnumerateArray().Select(static item => item.GetString()!), GetChildren(folder, permissions));
    }

    /// <summary>
    /// Gets the names of the children of the folder that <paramref name="permissions"/> show, or of every child without
    /// permissions, so that an order naming a hidden child is refused, and named, as one naming no child.
    /// </summary>
    public static IEnumerable<string> GetChildren(IInterceptorSubject folder, IUserPermissions? permissions)
    {
        var names = ChildOrdering.GetShownNames(folder);
        if (permissions is null)
        {
            return names;
        }

        var shownNames = folder.TryGetRegisteredSubject() is { } registered
            ? ChildOrdering.GetVisibleNames(registered, permissions)
            : [];
        return names.Where(shownNames.Contains);
    }

    /// <summary>
    /// Gets why an order with the given names is refused, or null when it is valid: each name is one of
    /// <paramref name="children"/> and given once.
    /// </summary>
    public static string? GetNamesError(IEnumerable<string> names, IEnumerable<string> children)
    {
        var childNames = new HashSet<string>(children, StringComparer.Ordinal);
        var listedNames = new HashSet<string>(StringComparer.Ordinal);
        var repeatedNames = new SortedSet<string>(StringComparer.Ordinal);
        var unknownNames = new List<string>();
        foreach (var name in names)
        {
            if (!listedNames.Add(name))
            {
                repeatedNames.Add(name);
            }
            else if (!childNames.Contains(name))
            {
                unknownNames.Add(name);
            }
        }

        if (repeatedNames.Count > 0)
        {
            return $"Names given more than once: {NameList.Format(repeatedNames)}.";
        }

        return unknownNames.Count > 0
            ? $"Names that are not children of the folder: {NameList.Format(unknownNames)}. Its children: {NameList.Format(childNames.Order(StringComparer.Ordinal))}."
            : null;
    }
}
