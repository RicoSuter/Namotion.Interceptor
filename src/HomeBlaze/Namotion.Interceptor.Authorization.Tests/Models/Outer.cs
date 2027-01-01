using Namotion.Interceptor.Attributes;

namespace Namotion.Interceptor.Authorization.Tests.Models;

public partial class Outer
{
    [InterceptorSubject]
    public partial class Nested
    {
        public partial bool IsOn { get; set; }
    }
}
