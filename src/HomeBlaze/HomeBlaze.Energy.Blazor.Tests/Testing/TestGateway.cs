using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Blazor.Tests.Testing;

/// <summary>A device that reports its connection and gives the values of a meter that is connected to it.</summary>
[InterceptorSubject]
public partial class TestGateway : IConfigurable, IConnectionState, ILastUpdatedProvider
{
    public TestGateway()
    {
        IsConnected = true;
    }

    public partial bool IsConnected { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }

    [State]
    public partial TestMeter? Meter { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
