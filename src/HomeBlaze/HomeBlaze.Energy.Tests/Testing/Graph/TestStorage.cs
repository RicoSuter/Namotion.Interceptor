using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A storage with the configuration file of one energy manager.</summary>
[InterceptorSubject]
public partial class TestStorage : IConfigurationWriter
{
    private readonly ConfigurableSubjectSerializer _serializer;

    public TestStorage(ConfigurableSubjectSerializer serializer)
    {
        _serializer = serializer;
    }

    public partial EnergyManager? Manager { get; set; }

    public string? File { get; private set; }

    public bool IsFailing { get; set; }

    /// <summary>Whether it writes nothing and reports that, as while it reconnects.</summary>
    public bool IsDisconnected { get; set; }

    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        if (IsFailing)
        {
            throw new IOException("The disk is full.");
        }

        if (IsDisconnected)
        {
            return Task.FromResult(false);
        }

        File = _serializer.Serialize(Manager!);
        return Task.FromResult(true);
    }
}
