using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace Namotion.Interceptor.OpcUa.Tests.Client.Models;

[InterceptorSubject]
public partial class RollbackLatePhaseParent
{
    [OpcUaNode("Items")]
    public partial RollbackCollectionItem[]? Items { get; set; }

    /// <summary>
    /// A plain value property alongside the collection. Its node is browsed by the attribute
    /// phase, which is the last phase of the level and so runs after the collection has bound.
    /// </summary>
    [OpcUaNode("Status")]
    public partial double Status { get; set; }
}
