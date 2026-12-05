using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Services.Metadata;

/// <summary>
/// Who may change metadata: the rule that the metadata dialog and the operations that write metadata share, asked with the
/// permissions of the caller.
/// </summary>
public static class MetadataWriteAccess
{
    /// <summary>
    /// Gets whether <paramref name="permissions"/> allow to write the metadata of the subject, or of its property
    /// <paramref name="propertyName"/>: it can have such metadata, see <see cref="MetadataValues.CanHaveMetadata"/>, and
    /// <see cref="IUserPermissions.CanWriteMetadata"/> allows it. Adds nothing, as the write itself adds missing metadata.
    /// </summary>
    public static bool CanWrite(IUserPermissions permissions, RegisteredSubject subject, string? propertyName) =>
        MetadataValues.CanHaveMetadata(subject, propertyName) && permissions.CanWriteMetadata(subject, propertyName);
}
