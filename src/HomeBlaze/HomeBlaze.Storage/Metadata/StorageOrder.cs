using System.Buffers;
using System.Text.Json;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Internal;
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
    /// Creates metadata whose order fills the slots of <paramref name="readableNames"/> with the given names first, then
    /// the other readable children in the order in which they are shown, and keeps every other child in its slot.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="names">Names of <paramref name="readableNames"/>, each once.</param>
    /// <param name="readableNames">The names of the children the caller may read, in the order in which they are shown.</param>
    public static JsonElement Create(IInterceptorSubject folder, string[] names, IReadOnlyCollection<string> readableNames)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            WriteOrder(writer, folder, names, readableNames);
            writer.WriteEndObject();
        }

        return JsonElement.Parse(buffer.WrittenSpan);
    }

    /// <summary>
    /// Replaces a non-empty order in the values with the one that <see cref="Create"/> builds from its names and the
    /// children that <paramref name="permissions"/> may read, so that the unreadable children keep their slots as with Set Order.
    /// </summary>
    /// <returns>The values with the order replaced, or null when they have no order or an empty one, which removes it.</returns>
    /// <exception cref="StorageRefusedException">The order names a child that is not readable, see <see cref="GetChildren"/>,
    /// or a name twice.</exception>
    /// <remarks>Reads the names as strings, so the values must have been accepted by <see cref="StorageMetadataWriter"/>.</remarks>
    public static JsonElement? RebuildOrder(IInterceptorSubject folder, JsonElement values, IUserPermissions permissions)
    {
        if (!values.TryGetProperty(MetadataKeys.Order, out var order) ||
            order.ValueKind != JsonValueKind.Array ||
            order.GetArrayLength() == 0)
        {
            return null;
        }

        string[] names = [.. order.EnumerateArray().Select(static item => item.GetString()!)];
        string[] readableNames = [.. GetChildren(folder, permissions)];
        if (GetNamesError(names, readableNames) is { } error)
        {
            throw new StorageRefusedException(error);
        }

        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in values.EnumerateObject())
            {
                if (property.NameEquals(MetadataKeys.Order))
                {
                    WriteOrder(writer, folder, names, readableNames);
                }
                else
                {
                    property.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return JsonElement.Parse(buffer.WrittenSpan);
    }

    /// <summary>
    /// Gets the names of the children of the folder that <paramref name="permissions"/> may read, so that an order naming an
    /// unreadable child is refused, and named, as one naming no child.
    /// </summary>
    public static IEnumerable<string> GetChildren(IInterceptorSubject folder, IUserPermissions permissions)
    {
        var names = ChildOrdering.GetOrderedNames(folder);
        var readableNames = folder.TryGetRegisteredSubject() is { } registered
            ? ChildOrdering.GetReadableNames(registered, permissions)
            : [];
        return names.Where(readableNames.Contains);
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

    private static void WriteOrder(Utf8JsonWriter writer, IInterceptorSubject folder, string[] names, IReadOnlyCollection<string> readableNames)
    {
        var namedNames = new HashSet<string>(names, StringComparer.Ordinal);
        string[] listedNames = [.. names, .. readableNames.Where(name => !namedNames.Contains(name))];
        writer.WriteStartArray(MetadataKeys.Order);
        foreach (var name in ChildOrdering.KeepHiddenPositions(ChildOrdering.GetOrderedNames(folder), listedNames))
        {
            writer.WriteStringValue(name);
        }

        writer.WriteEndArray();
    }
}
