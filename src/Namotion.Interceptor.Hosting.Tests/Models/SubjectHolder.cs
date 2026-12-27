using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

/// <summary>Holds one subject of any type, so a test can move it into and out of the graph.</summary>
[InterceptorSubject]
public partial class SubjectHolder
{
    public partial IInterceptorSubject? Child { get; set; }
}
