using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>The root of a graph, whose children are at <c>/name</c>. It counts how often a configuration was saved.</summary>
[InterceptorSubject]
public partial class TestRoot : IConfigurationWriter
{
    public TestRoot()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    /// <summary>How often a configuration was saved.</summary>
    public int SaveCount { get; private set; }

    /// <summary>Whether nothing can be saved: with an error, or true for a storage that only says so.</summary>
    public bool? IsSavingFailing { get; set; }

    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        if (IsSavingFailing == false)
        {
            throw new IOException("The disk is full.");
        }

        SaveCount += IsSavingFailing is null ? 1 : 0;
        return Task.FromResult(IsSavingFailing is null);
    }
}
