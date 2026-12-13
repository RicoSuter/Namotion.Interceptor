using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.OpcUa.Tests;

/// <summary>
/// A subject with state, a plain property, a folder of children and a property typed as the authorization subject.
/// </summary>
[InterceptorSubject]
public partial class TestRoot
{
    [State]
    public partial double Temperature { get; set; }

    public partial string? Plain { get; set; }

    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    public partial HomeBlaze.Authorization.Authorization? Authorization { get; set; }

    public partial IReadOnlyList<HomeBlaze.Authorization.Role> Roles { get; set; }

    public TestRoot()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
        Roles = [];
    }
}
