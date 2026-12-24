using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Networking;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Energy.Tests.Testing.Graph;

/// <summary>A hub with two meters that only knows whether it is connected, not when its meters were last read.</summary>
[InterceptorSubject]
public partial class TestHub : IConnectionState
{
    public TestHub()
    {
        IsConnected = true;
        First = new TestMeter();
        Second = new TestMeter();
    }

    public partial bool IsConnected { get; set; }

    public partial TestMeter First { get; set; }

    public partial TestMeter Second { get; set; }

    [Derived]
    [State]
    public bool IsOnline => IsConnected;

    [Derived]
    [State(Unit = StateUnit.Watt)]
    public decimal? Sum => First.Power + Second.Power;

    [Derived]
    [State(Unit = StateUnit.Watt)]
    public decimal? PowerWhileConnected => IsOnline ? First.Power : null;
}
