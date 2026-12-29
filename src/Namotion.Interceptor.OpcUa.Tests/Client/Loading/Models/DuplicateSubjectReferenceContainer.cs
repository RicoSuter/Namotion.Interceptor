using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class DuplicateSubjectReferenceContainer
{
    [OpcUaNode("Device")]
    public partial DictionaryReuseItem? Device { get; set; }
}
