using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Automation.Tests.Testing;

/// <summary>
/// The roles of HomeBlaze for tests. Linked into HomeBlaze.Automation.Tests and HomeBlaze.Automation.Blazor.Tests, so this part needs no test graph; <c>TestAuthorization.Graph.cs</c> holds the helpers over a test graph.
/// </summary>
internal static partial class TestAuthorization
{
    /// <summary>The roles of the automations of the tests that need no other: <c>everything</c>.</summary>
    public static readonly string[] Everything = [BuiltInRoles.EverythingName];

    /// <summary>The roles of HomeBlaze over the graph of the root, whose custom roles are the <c>Authorization</c> subjects in it.</summary>
    public static AuthorizationService CreateService(IInterceptorSubjectContext context, Func<IInterceptorSubject?> rootProvider) =>
        new(context, rootProvider);
}
