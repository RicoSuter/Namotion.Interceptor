using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class VariableSubjectRoot
{
    public VariableSubjectRoot()
    {
        Temperature = new VariableSubject();
    }

    [OpcUaNode("Temperature")]
    public partial VariableSubject Temperature { get; set; }

    [OpcUaNode("Alias")]
    public partial VariableSubject? Alias { get; set; }
}
