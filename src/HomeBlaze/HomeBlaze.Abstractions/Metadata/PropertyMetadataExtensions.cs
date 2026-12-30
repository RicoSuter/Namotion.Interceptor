using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Abstractions.Metadata;

/// <summary>
/// Reads the metadata that HomeBlaze keeps as registry attributes of a property.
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
}
