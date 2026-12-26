using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

[InterceptorSubject]
public abstract partial class UnfilteredLogsTestBase
{
    [Query(IsUnfiltered = true)]
    public virtual int GetRecentLogs() => 1;
}
