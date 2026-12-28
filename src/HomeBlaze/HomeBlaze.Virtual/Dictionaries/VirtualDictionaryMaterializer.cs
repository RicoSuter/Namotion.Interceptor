using System.Collections.Immutable;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Runtime;
using HomeBlaze.Virtual.Validation;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Dictionaries;

/// <summary>
/// Adds the dictionaries of a virtual subject and the JSON entries of their children as dynamic properties. Called by
/// <see cref="VirtualPropertyMaterializer"/> under the lifecycle lock.
/// </summary>
internal static class VirtualDictionaryMaterializer
{
    /// <summary>
    /// Adds the dictionary as a property without children and adds it to <see cref="VirtualRuntime.JsonDictionaries"/>. The
    /// children apply the item entries when the dictionary assigns them.
    /// </summary>
    public static void AddDictionary(
        RegisteredSubject subject,
        string name,
        VirtualProperty entry,
        string path,
        ImmutableHashSet<string> rejected,
        VirtualRuntime runtime,
        Attribute[] attributes)
    {
        // The validator has checked that the dictionary has a source, items and queries that parse.
        if (entry.Source is not { } source || entry.Items is not { } items ||
            !JsonDictionaryRead.TryParseQueries(entry.Json ?? string.Empty, entry.Key ?? string.Empty, out var query, out var key, out _))
        {
            throw new InvalidOperationException("The dictionary has no valid JSON query, source, key and items.");
        }

        var itemPath = path + JsonDictionary.ItemPathSuffix;
        var property = new VirtualDictionaryProperty(subject, name, attributes);
        runtime.JsonDictionaries.Add(new JsonDictionary(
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
    public static RegisteredSubjectProperty AddItemJson(RegisteredSubject subject, string name, JsonDictionaryItem item, Attribute[] attributes)
    {
        if (!item.Dictionary.TryGetItemEntry(name, out var index, out var itemEntry))
        {
            throw new InvalidOperationException("The item entry has no valid JSON query and data type.");
        }

        var jsonEntry = new JsonEntry(
            new PropertyReference(subject.Subject, name), item.GetEntryPath(name), item.Dictionary.Source, itemEntry.Query, itemEntry.DataType);
        // Before the property, so that the value the registry publishes when it adds the property is the one of the answer
        // that added the child: a later answer with the same value is no change.
        item.Add(index, jsonEntry);
        return subject.AddDerivedProperty(name, VirtualDataTypes.GetClrType(itemEntry.DataType), _ => jsonEntry.Value, null, attributes);
    }

    // The JSON item entries the validator did not reject, in their order.
    private static ImmutableArray<JsonDictionaryItemEntry> CreateItemEntries(
        IReadOnlyDictionary<string, VirtualProperty> items, string itemPath, ImmutableHashSet<string> rejected)
    {
        var itemEntries = ImmutableArray.CreateBuilder<JsonDictionaryItemEntry>();
        foreach (var (name, item) in items)
        {
            if (!VirtualPropertyValidator.IsIdentifier(name) || rejected.Contains(itemPath + SubjectPathResolver.Separator + name))
            {
                continue;
            }

            if (item.DataType is { } dataType && item.Json is { } json && JsonQuery.TryParse(json, item.Aggregate, out var query, out _))
            {
                itemEntries.Add(new JsonDictionaryItemEntry(name, query, dataType));
            }
        }

        return itemEntries.ToImmutable();
    }
}
