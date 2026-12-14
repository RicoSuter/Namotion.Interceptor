using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Blazor.Tests;

[InterceptorSubject]
public partial class TestMeter
{
    public partial decimal Power { get; set; }
}
