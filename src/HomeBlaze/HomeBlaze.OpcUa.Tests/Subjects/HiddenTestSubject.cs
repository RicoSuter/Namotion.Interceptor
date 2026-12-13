using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Security;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.OpcUa.Attributes;

namespace HomeBlaze.OpcUa.Tests.Subjects;

/// <summary>
/// A subject hidden from connectors with a state property, a member that only an OPC UA attribute maps, and children.
/// </summary>
[InterceptorSubject]
public partial class HiddenTestSubject : IHiddenFromConnectors
{
    [State]
    public partial string? Name { get; set; }

    [OpcUaNode("Secret")]
    public partial string? Secret { get; set; }

    public partial Dictionary<string, MemberTestSubject> Children { get; set; }

    public HiddenTestSubject()
    {
        Children = new Dictionary<string, MemberTestSubject>();
    }
}
