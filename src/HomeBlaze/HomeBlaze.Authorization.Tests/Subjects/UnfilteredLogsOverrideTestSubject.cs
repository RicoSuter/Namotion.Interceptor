using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

[InterceptorSubject]
public partial class UnfilteredLogsOverrideTestSubject : UnfilteredLogsTestBase
{
    [Query(Title = "Logs now")]
    public override int GetRecentLogs() => 2;
}
