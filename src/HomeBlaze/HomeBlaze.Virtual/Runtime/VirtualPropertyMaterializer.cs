using System.Collections.Immutable;
using System.ComponentModel;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Services;
using HomeBlaze.Virtual.Json;
using HomeBlaze.Virtual.Lists;
using HomeBlaze.Virtual.Model;
using HomeBlaze.Virtual.Validation;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Virtual.Runtime;

/// <summary>
/// Adds the entries of one level of a virtual subject to a registered subject as dynamic properties. Adds only what is
/// missing, so it can run on every attach: a subject that attaches again may keep its dynamic properties. Called by the
/// lifecycle handler of the subject of the level, under the lifecycle lock.
/// </summary>
internal sealed class VirtualPropertyMaterializer(VirtualRuntime runtime, JsonListItem? item)
{
    /// <summary>The attribute of an integral that holds the value it adds up.</summary>
    public const string IntegralSourceName = "IntegralSource";

    public const string TakenNameMessage = "The name is taken by another property of the subject.";

    // Marks what this materializer adds: a property of the same name that lacks it was added by someone else.
    private static readonly VirtualEntryAttribute EntryMarker = new();
    private static readonly Attribute[] EntryMarkerOnly = [EntryMarker];

    /// <summary>
    /// Adds the valid entries that are not in <paramref name="rejected"/>. An invalid or rejected entry is skipped with
    /// the entries below it; the validator reports it. An entry whose name is taken by a property this materializer did
    /// not add is skipped with the entries below it and added to <see cref="VirtualRuntime.TakenNames"/>.
    /// <paramref name="prefix"/> is the path in the tree of the level, null for the virtual subject. <paramref name="item"/>
    /// is the item of the child of a list, whose JSON entries it owns, or null.
    /// </summary>
    public static void Apply(
        RegisteredSubject subject,
        IReadOnlyDictionary<string, VirtualProperty>? entries,
        string? prefix,
        ImmutableHashSet<string> rejected,
        VirtualRuntime runtime,
        JsonListItem? item = null) =>
        new VirtualPropertyMaterializer(runtime, item).Apply(subject, entries, prefix, rejected);

    private void Apply(
        RegisteredSubject subject,
        IReadOnlyDictionary<string, VirtualProperty>? entries,
        string? prefix,
        ImmutableHashSet<string> rejected)
    {
        if (entries is null)
        {
            return;
        }

        foreach (var (name, entry) in entries)
        {
            var path = prefix is null ? name : prefix + SubjectPathResolver.Separator + name;
            if (!VirtualPropertyValidator.IsIdentifier(name) || rejected.Contains(path))
            {
                continue;
            }

            try
            {
                ApplyEntry(subject, name, entry, path, rejected);
            }
            catch (Exception exception)
            {
                // Lifecycle handlers must not throw, and one entry must not stop the others.
                runtime.Logger.LogError(exception, "The virtual property {Path} could not be added.", path);
            }
        }
    }

    private void ApplyEntry(RegisteredSubject subject, string name, VirtualProperty entry, string path, ImmutableHashSet<string> rejected)
    {
        var existing = subject.TryGetProperty(name);
        if (existing is not null && !IsEntry(existing, path))
        {
            return;
        }

        if (entry.Properties is { } children)
        {
            if (existing is null)
            {
                // The node applies its entries when this assignment attaches it.
                var node = new VirtualNode(name, children, path, rejected, runtime);
                subject.AddProperty(name, typeof(VirtualNode), _ => node, null, EntryMarkerOnly);
            }

            return;
        }

        if (entry.Items is not null)
        {
            if (existing is null)
            {
                VirtualListMaterializer.AddList(subject, name, entry, path, rejected, runtime, EntryMarkerOnly);
            }

            return;
        }

        var property = existing ?? AddProperty(subject, name, entry, path);
        ApplyAttributes(property, entry.Attributes, subject.Subject, path, rejected);
    }

    private void ApplyAttributes(
        RegisteredSubjectProperty owner,
        IReadOnlyDictionary<string, VirtualProperty>? attributes,
        IInterceptorSubject scope,
        string ownerPath,
        ImmutableHashSet<string> rejected)
    {
        if (attributes is null)
        {
            return;
        }

        foreach (var (name, entry) in attributes)
        {
            var path = ownerPath + "@" + name;
            if (!VirtualPropertyValidator.IsIdentifier(name) || rejected.Contains(path))
            {
                continue;
            }

            try
            {
                var existing = owner.TryGetAttribute(name);
                if (existing is not null && !IsEntry(existing, path))
                {
                    continue;
                }

                var attribute = existing
                    ?? AddValue(entry, scope, (type, read, write, reflectionAttributes) => owner.AddDerivedAttribute(name, type, read, write, reflectionAttributes));
                ApplyAttributes(attribute, entry.Attributes, scope, path, rejected);
            }
            catch (Exception exception)
            {
                // Lifecycle handlers must not throw, and one attribute must not stop the others.
                runtime.Logger.LogError(exception, "The virtual property attribute {Path} could not be added.", path);
            }
        }
    }

    // A property this materializer added is taken over; any other is left as it is and its entry is reported.
    private bool IsEntry(RegisteredSubjectProperty property, string path)
    {
        foreach (var attribute in property.ReflectionAttributes)
        {
            if (attribute is VirtualEntryAttribute)
            {
                return true;
            }
        }

        runtime.TakenNames.Add(new VirtualPropertyIssue(path, TakenNameMessage));
        return false;
    }

    private RegisteredSubjectProperty AddProperty(RegisteredSubject subject, string name, VirtualProperty entry, string path)
    {
        if (entry.Integral is not null)
        {
            return AddIntegral(subject, name, entry, path);
        }

        if (entry.Json is not null)
        {
            return item is null
                ? AddJson(subject, name, entry, path)
                : VirtualListMaterializer.AddItemJson(subject, name, item, CreateAttributes(entry.State));
        }

        return AddValue(entry, subject.Subject, (type, read, write, attributes) => subject.AddDerivedProperty(name, type, read, write, attributes));
    }

    // The property reads the entry, which needs the property to publish, so the entry is created after it.
    private RegisteredSubjectProperty AddJson(RegisteredSubject subject, string name, VirtualProperty entry, string path)
    {
        // The validator has checked that the entry has a data type, a source and a query that parses,
        // so parsing it again here cannot fail.
        if (entry.Json is not { } text || entry.Source is not { } source || entry.DataType is not { } dataType ||
            !JsonQuery.TryParse(text, out var query, out _))
        {
            throw new InvalidOperationException("The entry has no valid JSON query, source and data type.");
        }

        JsonEntry? jsonEntry = null;
        var property = subject.AddDerivedProperty(
            name, VirtualDataTypes.GetClrType(dataType), _ => jsonEntry?.Value, null, CreateAttributes(entry.State));
        jsonEntry = new JsonEntry(property.Reference, path, source, query, dataType);
        runtime.JsonEntries.Add(jsonEntry);
        return property;
    }

    private RegisteredSubjectProperty AddValue(
        VirtualProperty entry,
        IInterceptorSubject scope,
        Func<Type, Func<IInterceptorSubject, object?>, Action<IInterceptorSubject, object?>?, Attribute[], RegisteredSubjectProperty> add)
    {
        var dataType = entry.DataType!.Value;
        var type = VirtualDataTypes.GetClrType(dataType);
        var attributes = CreateAttributes(entry.State);
        if (entry.Path is { } path)
        {
            var binding = new VirtualBinding(path, dataType, scope, runtime);
            return add(type, binding.Read, binding.Write, attributes);
        }

        // The validator has checked that the entry has a path or an expression that parses.
        if (entry.Expression is not { } text || !VirtualExpression.TryParse(text, out var expression, out _))
        {
            throw new InvalidOperationException("The entry has no path and no valid expression.");
        }

        var evaluator = new VirtualExpressionEvaluator(expression, dataType, scope, runtime);
        return add(type, evaluator.Evaluate, null, attributes);
    }

    // The value to add up is a derived attribute of the sum, so it is recalculated like any other expression, and its
    // changes can be observed on their own.
    private RegisteredSubjectProperty AddIntegral(RegisteredSubject subject, string name, VirtualProperty entry, string path)
    {
        var integral = new VirtualIntegral(runtime.TimeProvider);
        var property = subject.AddDerivedProperty(
            name, VirtualDataTypes.GetClrType(VirtualDataType.Number), _ => integral.Value, null, CreateAttributes(entry.State));
        var source = AddValue(
            new VirtualProperty { Expression = entry.Integral, DataType = VirtualDataType.Number }, subject.Subject,
            (type, read, write, attributes) => property.AddDerivedAttribute(IntegralSourceName, type, read, write, attributes));
        runtime.Integrals.Add(property.Reference, source.Reference, integral, path);
        return property;
    }

    // PropertyAttributeInitializer turns these into the State registry attribute, as for a declared property.
    private static Attribute[] CreateAttributes(VirtualState? state)
    {
        if (state is null)
        {
            return EntryMarkerOnly;
        }

        var attribute = new StateAttribute { Title = state.Title };
        if (state.Unit is { } unit)
        {
            attribute.Unit = unit;
        }

        if (state.Position is { } position)
        {
            attribute.Position = position;
        }

        if (state.IsCumulative is { } isCumulative)
        {
            attribute.IsCumulative = isCumulative;
        }

        if (state.IsDiscrete is { } isDiscrete)
        {
            attribute.IsDiscrete = isDiscrete;
        }

        if (state.IsEstimated is { } isEstimated)
        {
            attribute.IsEstimated = isEstimated;
        }

        return state.Category is { } category
            ? [attribute, new CategoryAttribute(category), EntryMarker]
            : [attribute, EntryMarker];
    }

    [AttributeUsage(AttributeTargets.Property)]
    private sealed class VirtualEntryAttribute : Attribute;
}
