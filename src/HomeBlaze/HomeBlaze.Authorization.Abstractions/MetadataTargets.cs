using HomeBlaze.Abstractions;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization.Abstractions;

/// <summary>What can have metadata: a subject, in its dynamic property <see cref="KnownAttributes.Metadata"/>, and each of its properties, in its attribute of that name.</summary>
public static class MetadataTargets
{
    /// <summary>
    /// Gets whether the subject, or its property <paramref name="propertyName"/>, can have metadata, whether or not it has
    /// any, without adding anything. False when <paramref name="propertyName"/> names no property of the subject other
    /// than an attribute or the metadata of the subject, and when the registration is no longer the current one of the
    /// subject.
    /// </summary>
    public static bool CanHaveMetadata(RegisteredSubject subject, string? propertyName)
        => propertyName != KnownAttributes.Metadata &&
            ReferenceEquals(subject.Subject.TryGetRegisteredSubject(), subject) &&
            (propertyName is null || subject.TryGetProperty(propertyName) is { IsAttribute: false });
}
