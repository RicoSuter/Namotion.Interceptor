using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Plugins.Tests;

/// <summary>
/// Stands in for the storage that holds a provider's file: keeps the last configuration it was asked to write.
/// </summary>
[InterceptorSubject]
public partial class TestConfigurationWriter : IConfigurationWriter
{
    public ConfigurableSubjectSerializer? Serializer { get; set; }

    /// <summary>What the provider did not take from its file, which the storage hands to the serializer.</summary>
    public IReadOnlyCollection<SkippedConfigurationProperty> SkippedProperties { get; set; } = [];

    public string? WrittenConfiguration { get; private set; }

    public partial NuGetPluginProvider? Provider { get; set; }

    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        WrittenConfiguration = Serializer!.Serialize(subject, SkippedProperties, out _);
        return Task.FromResult(true);
    }
}
