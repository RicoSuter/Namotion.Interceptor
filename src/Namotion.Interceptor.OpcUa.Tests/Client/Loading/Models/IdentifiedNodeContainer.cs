using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class IdentifiedNodeContainer
{
    [OpcUaNode("State", NodeIdentifier = "5002")]
    public partial double State { get; set; }

    [OpcUaNode("Device", NodeIdentifier = "6002")]
    public partial DictionaryReuseItem? Device { get; set; }
}
