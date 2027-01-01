using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Security;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Tests.Testing;

[InterceptorSubject]
public partial class TestHiddenSubject : IHiddenFromConnectors
{
    [State]
    public partial decimal Value { get; set; }
}
