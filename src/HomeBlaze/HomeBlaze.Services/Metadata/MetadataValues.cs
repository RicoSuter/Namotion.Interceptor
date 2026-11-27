using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HomeBlaze.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Services.Metadata;

/// <summary>
/// Sets the metadata of a subject, in its dynamic property <see cref="KnownAttributes.Metadata"/>, and of a property,
/// in its attribute of that name. Neither has a setter, so the values change only here. A metadata store sets the
/// values it loads; a value set here is not persisted.
/// </summary>
public static class MetadataValues
{
    // The key in the data of a subject, by the name of the metadata property, of the value that this class added. On
    // the subject, as the registry builds new properties when a subject attaches again after a detach.
    private const string ValueKey = "HomeBlaze.MetadataValue";

    // Serializes the writers of the metadata of a subject. Its own and not the SyncRoot of the subject, which the library
    // takes as well, for instance while it adds a property.
    private static readonly ConditionalWeakTable<IInterceptorSubject, object> Locks = new();

    /// <summary>
    /// Sets the metadata of the subject, or of its property <paramref name="propertyName"/>. The property or attribute
    /// is added on the first value that is not null and stays, as the registry cannot remove a property, so null is set
    /// to remove the metadata. A dictionary with the same keys and values changes nothing, and so does a registration
    /// that is no longer the current one of the subject.
    /// </summary>
    /// <remarks>
    /// Holds the lock of the subject, see <see cref="GetLock"/>, as two first values at once would add the property
    /// twice, and the registry does not check that. A caller that reads the values from state that another thread
    /// changes reads them while it holds the same lock. The change is published while the lock is held, so whatever
    /// handles it synchronously must not write a property that holds subjects: that takes the lifecycle lock of the
    /// context, while a thread that attaches a subject holds the lifecycle lock and waits for this one.
    /// </remarks>
    public static void Set(RegisteredSubject subject, string? propertyName, ImmutableDictionary<string, JsonElement>? values)
    {
        var name = GetMemberName(propertyName);
        lock (GetLock(subject.Subject))
        {
            // The registration of the caller is stale when the subject was detached and attached again since it was read,
            // or detached for good. Its values may be those of its previous place; the attach applies the current ones.
            if (!ReferenceEquals(subject.Subject.TryGetRegisteredSubject(), subject))
            {
                return;
            }

            if (subject.Subject.Data.TryGetValue((name, ValueKey), out var data))
            {
                var value = (StrongBox<ImmutableDictionary<string, JsonElement>?>)data!;
                if (!HaveSameContent(value.Value, values) && subject.TryGetProperty(name) is { } property)
                {
                    property.Reference.SetPropertyValueWithInterception(
                        values, value.Value, (_, newValue) => value.Value = (ImmutableDictionary<string, JsonElement>?)newValue);
                }
            }
            else if (values is not null && subject.TryGetProperty(name) is null)
            {
                // A property of that name that the subject has of its own is left alone.
                Add(subject, name, propertyName, values);
            }
        }
    }

    /// <summary>
    /// Gets the member that <see cref="Set"/> sets the metadata of the subject, or of its property
    /// <paramref name="propertyName"/>, in, so that a caller can check access to it before a write: the dynamic property
    /// <see cref="KnownAttributes.Metadata"/> of the subject, or that attribute of the property. A missing member is
    /// added with null, which is the same as no metadata and the state that a removal leaves. Null when
    /// <paramref name="propertyName"/> names no property of the subject other than an attribute or the metadata of the
    /// subject, as such metadata cannot be set, and when the registration is no longer the current one of the subject.
    /// </summary>
    /// <remarks>Holds the lock of the subject, see <see cref="Set"/>.</remarks>
    public static RegisteredSubjectProperty? GetOrAddMember(RegisteredSubject subject, string? propertyName)
    {
        if (propertyName == KnownAttributes.Metadata)
        {
            return null;
        }

        var name = GetMemberName(propertyName);
        lock (GetLock(subject.Subject))
        {
            // A value added to a stale registration would be kept in the data of the subject, where Set would find it
            // without the property of the current registration and then set nothing.
            if (!ReferenceEquals(subject.Subject.TryGetRegisteredSubject(), subject))
            {
                return null;
            }

            if (subject.TryGetProperty(name) is { } member)
            {
                return member;
            }

            Add(subject, name, propertyName, null);
            return subject.TryGetProperty(name);
        }
    }

    /// <summary>
    /// Gets the member to check access to before <see cref="Set"/> writes the metadata of the subject, or of its property
    /// <paramref name="propertyName"/>, without changing the graph: the member that holds it, see <see cref="GetOrAddMember"/>,
    /// or while there is none, an unregistered stand-in with the name, type and attributes that <see cref="Set"/> adds it
    /// with. Rules name a metadata member by its path whatever its value, so a check decides about the stand-in as about
    /// the member the first write adds. The stand-in is never registered and has no value: use it for the check only,
    /// and never read its value. Null in the cases that <see cref="GetOrAddMember"/> gives null.
    /// </summary>
    public static RegisteredSubjectProperty? GetMemberToCheck(RegisteredSubject subject, string? propertyName)
    {
        if (propertyName == KnownAttributes.Metadata || !ReferenceEquals(subject.Subject.TryGetRegisteredSubject(), subject))
        {
            return null;
        }

        var name = GetMemberName(propertyName);
        if (subject.TryGetProperty(name) is { } member)
        {
            return member;
        }

        if (propertyName is null)
        {
            return new RegisteredSubjectProperty(subject, name, typeof(ImmutableDictionary<string, JsonElement>), []);
        }

        return subject.TryGetProperty(propertyName) is { IsAttribute: false }
            ? new RegisteredSubjectProperty(
                subject, name, typeof(ImmutableDictionary<string, JsonElement>), [new PropertyAttributeAttribute(propertyName, KnownAttributes.Metadata)])
            : null;
    }

    /// <summary>Gets the lock that <see cref="Set"/> holds for the subject, the same instance on each call.</summary>
    public static object GetLock(IInterceptorSubject subject)
        => Locks.GetValue(subject, static _ => new object());

    // The same keys with values that are equal as JSON; a file that is read again gives new instances of the entries
    // that did not change.
    private static bool HaveSameContent(ImmutableDictionary<string, JsonElement>? current, ImmutableDictionary<string, JsonElement>? values)
    {
        if (ReferenceEquals(current, values))
        {
            return true;
        }

        if (current is null || values is null || current.Count != values.Count)
        {
            return false;
        }

        foreach (var (key, value) in current)
        {
            if (!values.TryGetValue(key, out var otherValue) || !JsonElement.DeepEquals(value, otherValue))
            {
                return false;
            }
        }

        return true;
    }

    private static string GetMemberName(string? propertyName)
        => propertyName is null ? KnownAttributes.Metadata : $"{propertyName}@{KnownAttributes.Metadata}";

    private static void Add(RegisteredSubject subject, string name, string? propertyName, ImmutableDictionary<string, JsonElement>? values)
    {
        var value = new StrongBox<ImmutableDictionary<string, JsonElement>?>(values);
        if (propertyName is null)
        {
            subject.AddProperty(KnownAttributes.Metadata, typeof(ImmutableDictionary<string, JsonElement>), _ => value.Value, null);
        }
        else if (subject.TryGetProperty(propertyName) is { IsAttribute: false } attributedProperty)
        {
            attributedProperty.AddAttribute(KnownAttributes.Metadata, typeof(ImmutableDictionary<string, JsonElement>), _ => value.Value, null);
        }
        else
        {
            return;
        }

        subject.Subject.Data[(name, ValueKey)] = value;
    }
}
