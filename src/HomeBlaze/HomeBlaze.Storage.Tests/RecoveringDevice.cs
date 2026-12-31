using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Storage.Tests;

/// <summary>A configurable subject whose constructor throws <see cref="Failure"/> while it is set, which each test does first.</summary>
[InterceptorSubject]
public partial class RecoveringDevice : IConfigurable
{
    public RecoveringDevice()
    {
        if (Failure is { } failure)
        {
            throw failure;
        }
    }

    public static Exception? Failure { get; set; }

    [Configuration]
    public partial string? Name { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
