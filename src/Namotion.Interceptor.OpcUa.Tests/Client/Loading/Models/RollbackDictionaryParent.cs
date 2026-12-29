using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class RollbackDictionaryParent
{
    [OpcUaNode("Entries")]
    public partial IReadOnlyDictionary<string, RollbackCollectionItem>? Entries { get; set; }
}
