using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class DuplicateCollectionContainer
{
    [OpcUaNode("Items")]
    public partial DictionaryReuseItem[]? Items { get; set; }
}
