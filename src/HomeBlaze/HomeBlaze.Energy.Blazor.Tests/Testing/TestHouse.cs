using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A device that consists of others.</summary>
[InterceptorSubject]
public partial class TestHouse : IConfigurable, ITitleProvider
{
    public partial string? Title { get; set; }

    [State]
    public partial TestMeter? Meter { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
