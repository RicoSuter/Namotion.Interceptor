using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;
using Namotion.Interceptor.OpcUa.Mapping;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
[OpcUaNode("VariableSubject", NodeClass = OpcUaNodeClass.Variable)]
public partial class VariableSubject
{
    [OpcUaNode("Value")]
    [OpcUaValue]
    public partial double Value { get; set; }

    [OpcUaNode("Unit")]
    public partial string? Unit { get; set; }
}
