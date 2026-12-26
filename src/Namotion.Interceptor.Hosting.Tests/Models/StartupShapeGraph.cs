using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Hosting.Tests.Models;

[InterceptorSubject]
public partial class StartupShapeGraph
{
    public partial StartupShapeSubject[]? Children { get; set; }
}
