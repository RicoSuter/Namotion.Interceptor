using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class RollbackCollectionItem
{
    [OpcUaNode("Value")]
    public partial double Value { get; set; }
}
