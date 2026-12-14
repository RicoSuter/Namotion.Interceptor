using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Virtual.Tests.Testing;

/// <summary>An agent: the system rules of non-human principals deny every action on its members, and it has a public setter.</summary>
[InterceptorSubject]
public partial class TestAgent : IAgentPrincipal
{
    public TestAgent()
    {
        Roles = [];
        Note = "private";
    }

    public partial string[] Roles { get; set; }

    [State]
    public partial string? Note { get; set; }
}
