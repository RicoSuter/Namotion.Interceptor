using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Lists;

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
    public static RegisteredSubjectProperty AddItemJson(RegisteredSubject subject, string name, JsonListItem item, Attribute[] attributes)
    {
        var index = item.IndexOf(name);
        if (index < 0)
        {
            throw new InvalidOperationException("The item entry has no valid JSON query and data type.");
        }

        var itemEntry = item.List.ItemEntries[index];
        var jsonEntry = new JsonEntry(
            new PropertyReference(subject.Subject, name), item.GetEntryPath(name), item.List.Source, itemEntry.Query, itemEntry.DataType);
        // Before the property, so that the value the registry publishes when it adds the property is the one of the answer
        // that added the child: a later answer with the same value is no change.
        item.Add(index, jsonEntry);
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
}
