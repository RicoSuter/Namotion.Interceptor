using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Tests.Testing;

[InterceptorSubject]
public partial class TestMeter
{
    [State]
    public partial decimal? Power { get; set; }

    [State]
    public partial int Mode { get; set; }

    [State]
    public partial decimal? Energy { get; internal set; }

    [Configuration(IsSecret = true)]
    public partial string? ApiKey { get; set; }
}
