using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>Has a property whose value is another one on every read.</summary>
[InterceptorSubject]
public partial class TestReadCounter
{
    private long _reads;

    [State]
    [Derived]
    public decimal Reads => Interlocked.Increment(ref _reads);
}
