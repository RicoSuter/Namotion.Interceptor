using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Models;

[InterceptorSubject]
public partial class BindingOrderRoot
{
    [OpcUaNode("Items")]
    public partial RollbackReferenceParent[]? Items { get; set; }
}
