using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Components.Tests;

[InterceptorSubject]
public partial class TestMeter
{
    public partial decimal Power { get; set; }

    [Configuration]
    public partial string? Host { get; set; }

    public partial TestAgent? Agent { get; set; }

    [Operation]
    public void Restart()
    {
        // An operation to be listed; it does nothing.
    }
}
