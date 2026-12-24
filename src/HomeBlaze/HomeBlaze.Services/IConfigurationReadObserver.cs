namespace HomeBlaze.Services;

/// <summary>
/// A configurable subject that wants to know which of its configuration properties could not be read, for example to
/// show it in its status instead of running with the default or old value of such a property.
/// </summary>
public interface IConfigurationReadObserver
{
    /// <summary>
    /// Called by <see cref="ConfigurableSubjectSerializer"/> each time it has read a configuration into this subject,
    /// after the properties are set. Not called for a subject that is nested in the configuration of another one.
    /// <see cref="ConfigurableSubjectSerializer.GetDefaultConfiguration"/> also calls it, on a subject that is never used.
    /// </summary>
    /// <param name="skipped">The properties that were left as they were, empty when all of them could be read.</param>
    /// <param name="isReadAgain">
    /// False for the configuration that the subject was just created with, which is not applied. True for a subject that
    /// existed before: <see cref="Abstractions.IConfigurable.ApplyConfigurationAsync"/> follows for what was read, unless the
    /// caller discards the subject because of a skipped property.
    /// </param>
    void OnConfigurationRead(IReadOnlyList<SkippedConfigurationProperty> skipped, bool isReadAgain);
}
