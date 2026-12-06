using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

/// <summary>An agent in the graph, which the system rules shield.</summary>
[InterceptorSubject]
public partial class TestAgent : IAgentPrincipal
{
    public TestAgent()
    {
        Roles = [];
    }

    [State]
    public partial string[] Roles { get; set; }

    [State]
    public partial string? Status { get; set; }

    IReadOnlyCollection<string> IPrincipal.Roles => Roles;

    [Operation]
    public Task StopAsync() => Task.CompletedTask;
}
