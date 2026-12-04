using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Storage.Abstractions.Metadata;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Services.Metadata;

/// <summary>
/// Who may change metadata and the order of a folder: the rule that the metadata dialog, the operations that write
/// metadata and the tools of agents share, asked with the permissions of the caller.
/// </summary>
public static class MetadataWriteAccess
{
    /// <summary>
    /// Gets whether <paramref name="permissions"/> allow to write the metadata of the subject, or of its property
    /// <paramref name="propertyName"/>: it can have such metadata, see <see cref="MetadataValues.CanHaveMetadata"/>, and
    /// <see cref="IUserPermissions.CanWriteMetadata"/> allows it. Adds nothing, as the write itself adds missing metadata.
    /// </summary>
    public static bool CanWrite(IUserPermissions permissions, RegisteredSubject subject, string? propertyName)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(subject);

        return MetadataValues.CanHaveMetadata(subject, propertyName) && permissions.CanWriteMetadata(subject, propertyName);
    }

    /// <summary>
    /// Gets why <paramref name="permissions"/> may not set metadata of <paramref name="target"/>, or of its property
    /// <paramref name="propertyName"/>, or null when they may: the target must be shown, a property it has must be
    /// readable, and they must allow to write the metadata, see <see cref="CanWrite"/>. Null as well for metadata the
    /// target cannot have, which the write refuses with its own reason.
    /// </summary>
    public static MetadataWriteRefusal? GetRefusal(IUserPermissions permissions, RegisteredSubject target, string? propertyName)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(target);

        if (!permissions.CanShow(target))
        {
            return MetadataWriteRefusal.SubjectNotShown;
        }

        if (propertyName is not null && target.TryGetProperty(propertyName) is { IsAttribute: false } property && !permissions.CanRead(property))
        {
            return MetadataWriteRefusal.PropertyNotReadable;
        }

        if (!MetadataValues.CanHaveMetadata(target, propertyName))
        {
            return null;
        }

        return permissions.CanWriteMetadata(target, propertyName) ? null : MetadataWriteRefusal.NotWritable;
    }

    /// <summary>
    /// Gets the names of the children of <paramref name="container"/> that <paramref name="permissions"/> show, see
    /// <see cref="IUserPermissions.CanShow"/>: none when they do not allow to read the member that holds the children.
    /// An order that a caller writes may name only these.
    /// </summary>
    public static HashSet<string> GetShownChildNames(IUserPermissions permissions, RegisteredSubject container)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(container);

        return container.TryGetProperty(IMetadataContainer.ChildrenPropertyName) is { } children && permissions.CanRead(children)
            ? ChildOrdering.GetListedNames(container, permissions, static (permissions, _, child) => permissions.CanShow(child.Subject))
            : new HashSet<string>(StringComparer.Ordinal);
    }
}

/// <summary>Why <see cref="MetadataWriteAccess.GetRefusal"/> refuses to set metadata.</summary>
public enum MetadataWriteRefusal
{
    /// <summary>The caller is not shown the subject, which a caller treats as missing.</summary>
    SubjectNotShown,

    /// <summary>The caller may not read the property, which a caller treats as missing.</summary>
    PropertyNotReadable,

    /// <summary>The caller may not write the metadata.</summary>
    NotWritable
}
