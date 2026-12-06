using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

namespace HomeBlaze.Authorization.Tests.Subjects;

/// <summary>A principal in the graph, as an agent is.</summary>
[InterceptorSubject]
public partial class TestPrincipal : IPrincipal
{
    public TestPrincipal()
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
