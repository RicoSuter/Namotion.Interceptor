using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Blazor.Tests;

[InterceptorSubject]
public partial class TestMeter
{
    public partial decimal Power { get; set; }

    [Configuration]
    public partial string? Host { get; set; }
}
