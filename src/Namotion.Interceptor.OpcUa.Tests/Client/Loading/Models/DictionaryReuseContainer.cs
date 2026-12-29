using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class DictionaryReuseContainer
{
    [OpcUaNode("Items")]
    public partial IReadOnlyDictionary<int, DictionaryReuseItem> Items { get; set; }
}
