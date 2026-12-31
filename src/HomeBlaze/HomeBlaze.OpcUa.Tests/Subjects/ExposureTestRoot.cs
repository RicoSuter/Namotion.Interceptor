using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.OpcUa.Tests.Subjects;

/// <summary>
/// A subject with state, a plain property, a folder of children and properties typed as subjects hidden from connectors.
/// </summary>
[InterceptorSubject]
public partial class ExposureTestRoot
{
    [State]
    public partial double Temperature { get; set; }

    public partial string? Plain { get; set; }

    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public partial HomeBlaze.Authorization.Authorization? Authorization { get; set; }

    public partial IReadOnlyList<HomeBlaze.Authorization.Role> Roles { get; set; }

    public partial AttributedHiddenTestSubject? AttributedHidden { get; set; }

    public ExposureTestRoot()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
        Roles = [];
    }
}
