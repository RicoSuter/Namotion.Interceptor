using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class StringKeyDictionaryContainer
{
    [OpcUaNode("Items")]
    public partial IReadOnlyDictionary<string, DictionaryReuseItem>? Items { get; set; }
}
