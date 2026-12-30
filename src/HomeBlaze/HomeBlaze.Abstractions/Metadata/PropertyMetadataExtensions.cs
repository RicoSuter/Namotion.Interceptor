using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Abstractions.Metadata;

/// <summary>
/// Reads the metadata that HomeBlaze keeps as registry attributes of a property, and what follows from it.
/// </summary>
/// <remarks>
/// Each call scans the properties of the subject, so read the metadata once when it is used several times.
/// </remarks>
public static class PropertyMetadataExtensions
{
    /// <summary>
    /// Gets the <see cref="StateMetadata"/> of a property, or null when it is no [State] property.
    /// </summary>
    public static StateMetadata? TryGetStateMetadata(this RegisteredSubjectProperty property) =>
        property.TryGetAttribute(KnownAttributes.State)?.GetValue() as StateMetadata;

    /// <summary>
    /// Gets the <see cref="ConfigurationMetadata"/> of a property, or null when it is no [Configuration] property.
    /// </summary>
    public static ConfigurationMetadata? TryGetConfigurationMetadata(this RegisteredSubjectProperty property) =>
        property.TryGetAttribute(KnownAttributes.Configuration)?.GetValue() as ConfigurationMetadata;

    /// <summary>
    /// Gets whether a property is a [Configuration] property.
    /// </summary>
    public static bool IsConfigurationProperty(this RegisteredSubjectProperty property) =>
        property.TryGetAttribute(KnownAttributes.Configuration) is not null;

    /// <summary>
    /// Gets whether the value of the property may be read and shown: an intercepted (partial) property, a derived property
    /// or a property with <see cref="StateMetadata"/>, that is no secret configuration property and is not marked with
    /// <see cref="ExcludeFromExpressionsAttribute"/>.
    /// </summary>
    /// <remarks>
    /// The value may have no change notifications: whatever waits for a change of the property must also check that
    /// <see cref="StateMetadata.PublishesChanges"/> is not false. The value itself can be a subject or an object with secret
    /// members: do not serialize it as a whole, and check each property of a subject that is read.
    /// </remarks>
    public static bool IsReadable(this RegisteredSubjectProperty property)
    {
        if (property.TryGetConfigurationMetadata()?.IsSecret == true)
        {
            return false;
        }

        var isDerived = false;
        foreach (var attribute in property.ReflectionAttributes)
        {
            // The metadata is added only after a subject is known, so until then the attribute tells that it is secret.
            if (attribute is ExcludeFromExpressionsAttribute or ConfigurationAttribute { IsSecret: true })
            {
                return false;
            }

            isDerived |= attribute is DerivedAttribute;
        }

        return isDerived || property.Reference.Metadata.IsIntercepted || property.TryGetStateMetadata() is not null;
    }
}
