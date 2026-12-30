using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class CyclicSubject
{
    [OpcUaNode("Name")]
    public partial string? Name { get; set; }

    [OpcUaNode("First")]
    public partial CyclicSubject? First { get; set; }

    [OpcUaNode("Second")]
    public partial CyclicSubject? Second { get; set; }

    [OpcUaNode("Items")]
    public partial CyclicSubject[]? Items { get; set; }
}
