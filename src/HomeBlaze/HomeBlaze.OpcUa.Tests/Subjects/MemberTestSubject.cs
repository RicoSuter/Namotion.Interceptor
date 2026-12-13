using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace HomeBlaze.OpcUa.Tests.Subjects;

/// <summary>
/// An ordinary subject with a state property and a member that only an OPC UA attribute maps.
/// </summary>
[InterceptorSubject]
public partial class MemberTestSubject
{
    [State]
    public partial string? Name { get; set; }

    [OpcUaNode("Secret")]
    public partial string? Secret { get; set; }
}
