using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// Adds the lists of a virtual subject and the JSON entries of their children as dynamic properties. Called by
/// <see cref="VirtualPropertyMaterializer"/> under the lifecycle lock.
/// </summary>
internal static class VirtualListMaterializer
{
    /// <summary>
    /// Adds the list as a property without children and adds it to <see cref="VirtualRuntime.JsonLists"/>. The children
    /// apply the item entries when the list assigns them.
    /// </summary>
    public static void AddList(
        RegisteredSubject subject,
        string name,
        VirtualProperty entry,
        string path,
        ImmutableHashSet<string> rejected,
        VirtualRuntime runtime,
        Attribute[] attributes)
    {
        // The validator has checked that the list has a source, items and queries that parse.
        if (entry.Source is not { } source || entry.Items is not { } items ||
            !JsonListRead.TryParseQueries(entry.Json ?? string.Empty, entry.Key ?? string.Empty, out var query, out var key, out _))
        {
            throw new InvalidOperationException("The list has no valid JSON query, source, key and items.");
        }

        var itemPath = path + JsonList.ItemPathSuffix;
        var property = VirtualListProperty.Add(subject, name, attributes);
        runtime.JsonLists.Add(new JsonList(
            path,
            source,
            query,
            key,
            CreateItemEntries(items, itemPath, rejected),
            property,
            item => new VirtualNode(item.Key, items, itemPath, rejected, runtime, item)));
    }

    /// <summary>
    /// Adds the JSON entry of the item entry with the name to the item, with the initial value of the item, and then the
    /// property that reads it.
    /// </summary>
    public static RegisteredSubjectProperty AddItemJson(RegisteredSubject subject, string name, string path, JsonListItem item, Attribute[] attributes)
    {
        var itemEntry = item.Find(name) ?? throw new InvalidOperationException("The item entry has no valid JSON query and data type.");
        var jsonEntry = new JsonEntry(
            new PropertyReference(subject.Subject, name), GetItemPath(path, item.Key), item.Source, itemEntry.Query, itemEntry.DataType);
        // Before the property, so that the value the registry publishes when it adds the property is the one of the answer
        // that added the child: a later answer with the same value is no change.
        item.Add(name, jsonEntry);
        return subject.AddDerivedProperty(name, VirtualDataTypes.GetClrType(itemEntry.DataType), _ => jsonEntry.Value, null, attributes);
    }

    // The JSON item entries the validator did not reject, in their order.
    private static ImmutableArray<JsonListItemEntry> CreateItemEntries(
        IReadOnlyDictionary<string, VirtualProperty> items, string itemPath, ImmutableHashSet<string> rejected)
    {
        var itemEntries = ImmutableArray.CreateBuilder<JsonListItemEntry>();
        foreach (var (name, item) in items)
        {
            if (VirtualPropertyValidator.IsIdentifier(name) && !rejected.Contains(itemPath + SubjectPathResolver.Separator + name) &&
                item.DataType is { } dataType && TryParse(item.Json, out var query))
            {
                itemEntries.Add(new JsonListItemEntry(name, query, dataType));
            }
        }

        return itemEntries.ToImmutable();
    }

    private static bool TryParse(string? text, [NotNullWhen(true)] out JsonQuery? query)
    {
        query = null;
        return text is not null && JsonQuery.TryParse(text, out query, out _);
    }

    // The path of an item entry with the key of its child instead of the '*' of all children, such as Channels[1]/Snr.
    private static string GetItemPath(string path, string key)
    {
        var index = path.LastIndexOf(JsonList.ItemPathSuffix, StringComparison.Ordinal);
        return $"{path.AsSpan(0, index)}[{key}]{path.AsSpan(index + JsonList.ItemPathSuffix.Length)}";
    }
}
