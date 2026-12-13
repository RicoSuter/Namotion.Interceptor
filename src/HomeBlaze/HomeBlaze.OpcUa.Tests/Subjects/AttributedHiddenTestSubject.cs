using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Security;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace HomeBlaze.OpcUa.Tests.Subjects;

/// <summary>
/// A subject hidden from connectors whose type carries an OPC UA node attribute, so the attribute mapper maps its holders.
/// </summary>
[OpcUaNode("AttributedHidden")]
[InterceptorSubject]
public partial class AttributedHiddenTestSubject : IHiddenFromConnectors
{
    [State]
    public partial string? Name { get; set; }
}
