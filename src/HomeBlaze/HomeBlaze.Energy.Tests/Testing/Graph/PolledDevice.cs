using HomeBlaze.Abstractions.Common;
using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A device that knows its connection and its last update, with values in a subject below it that knows neither.</summary>
[InterceptorSubject]
public partial class PolledDevice : IConnectionState, ILastUpdatedProvider
{
    public PolledDevice()
    {
        IsConnected = true;
        Meter = new TestMeter();
    }

    public partial bool IsConnected { get; set; }

    public partial DateTimeOffset? LastUpdated { get; set; }

    public partial TestMeter Meter { get; set; }
}
