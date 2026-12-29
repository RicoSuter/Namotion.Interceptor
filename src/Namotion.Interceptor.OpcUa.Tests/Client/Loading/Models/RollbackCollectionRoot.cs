using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Loading.Models;

[InterceptorSubject]
public partial class RollbackCollectionRoot
{
    [OpcUaNode("Parent")]
    public partial RollbackCollectionParent? Parent { get; set; }
}
