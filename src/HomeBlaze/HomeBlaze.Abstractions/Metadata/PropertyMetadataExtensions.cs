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
    /// Gets the display name of a property: the title of its <see cref="StateMetadata"/>, else its name.
    /// </summary>
    public static string GetDisplayName(this RegisteredSubjectProperty property) =>
        property.TryGetStateMetadata()?.Title is { Length: > 0 } title ? title : property.Name;

    /// <summary>
    /// Gets whether the value of the property may be read and shown: an intercepted (partial) property, a derived property
    /// or a property with <see cref="StateMetadata"/>, that is no secret configuration property and is not marked with
    /// <see cref="ExcludeFromExpressionsAttribute"/>.
    /// </summary>
    /// <remarks>
    /// A plain public property without state metadata is registered as well, but it can hold internal data, such as the text
    /// of an answer while an agent writes it. The value of a readable property may have no change notifications: whatever
    /// waits for a change uses <see cref="IsExpressionReadable"/>. The value can also be a subject or an object with secret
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

    /// <summary>
    /// Gets whether an expression or a subject may read the value of the property and wait for its changes: the property is
    /// <see cref="IsReadable"/>, and it is an intercepted (partial) property, a derived property or a property whose
    /// <see cref="StateMetadata"/> says that it publishes its changes.
    /// </summary>
    /// <remarks>
    /// What only renders a page uses <see cref="IsReadable"/>. The value itself can hold secret members, as described there.
    /// </remarks>
    public static bool IsExpressionReadable(this RegisteredSubjectProperty property) =>
        property.IsReadable() &&
        // The metadata is only read where it can say no: a reader that is derived would depend on it.
        (property.Reference.Metadata is { IsIntercepted: true } or { IsDerived: true } ||
         property.TryGetStateMetadata()?.PublishesChanges != false);
}
