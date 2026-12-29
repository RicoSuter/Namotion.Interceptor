using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class RollbackReferenceRoot
{
    [OpcUaNode("Parent")]
    public partial RollbackReferenceParent? Parent { get; set; }
}
