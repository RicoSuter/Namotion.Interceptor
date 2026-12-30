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
    /// Gets whether an expression may read the value of the property: an intercepted (partial) property, a derived
    /// property or a property with <see cref="StateMetadata"/> (marked with <see cref="StateAttribute"/>, also through an
    /// interface) that says that it publishes its changes, that is no secret configuration property and is not marked with
    /// <see cref="ExcludeFromExpressionsAttribute"/>.
    /// </summary>
    /// <remarks>
    /// A plain public property without state metadata is registered as well, but it is no tracked value of the subject
    /// and can hold internal data, such as the text of an answer while an agent writes it, so it is not shown.
    /// What only renders a page uses <see cref="IsRenderable"/>.
    /// </remarks>
    public static bool IsDisplayable(this RegisteredSubjectProperty property) =>
        property.IsRenderable() &&
        // The metadata is only read where it can say no: a reader that is derived would depend on it.
        (property.Reference.Metadata is { IsIntercepted: true } or { IsDerived: true } ||
         property.TryGetStateMetadata()?.PublishesChanges != false);

    /// <summary>
    /// Gets whether the render of a page may show the value of the property: one that <see cref="IsDisplayable"/>, or one whose
    /// <see cref="StateMetadata.PublishesChanges"/> is false.
    /// </summary>
    /// <remarks>
    /// Only for a render, which records the sources of the value and follows them. Anything that waits for a change of the
    /// property itself would wait forever.
    /// </remarks>
    public static bool IsRenderable(this RegisteredSubjectProperty property)
    {
        if (property.TryGetConfigurationMetadata()?.IsSecret == true)
        {
            return false;
        }

        var isDerived = false;
        foreach (var attribute in property.ReflectionAttributes)
        {
            if (attribute is ExcludeFromExpressionsAttribute)
            {
                return false;
            }

            isDerived |= attribute is DerivedAttribute;
        }

        return isDerived || property.Reference.Metadata.IsIntercepted || property.TryGetStateMetadata() is not null;
    }
}
