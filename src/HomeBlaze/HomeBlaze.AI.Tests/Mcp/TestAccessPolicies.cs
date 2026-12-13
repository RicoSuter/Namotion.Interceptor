using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Tests;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>Access policies compiled as the authorization service compiles them, with the system rules.</summary>
internal static class TestAccessPolicies
{
    /// <summary>
    /// The policy of <see cref="TestRoles.AllowAll"/>, everything the system rules leave, over the graph of
    /// <paramref name="root"/>.
    /// </summary>
    public static AuthorizationMcpAccessPolicy AllowAll(IInterceptorSubject root) => Create(TestRoles.AllowAllName, root);

    /// <summary>The policy of the default role of agents, operator, over the graph of <paramref name="root"/>.</summary>
    public static AuthorizationMcpAccessPolicy Operator(IInterceptorSubject root) => Create(BuiltInRoles.OperatorName, root);

    /// <summary>
    /// The policy of the built-in role agent, which an agent that changes pages gets, over the graph of
    /// <paramref name="root"/>.
    /// </summary>
    public static AuthorizationMcpAccessPolicy Agent(IInterceptorSubject root) => Create(BuiltInRoles.AgentName, root);

    /// <summary>
    /// Compiles the policy of the built-in roles, <see cref="TestRoles.AllowAll"/> and <paramref name="customRoles"/> for
    /// <paramref name="roleName"/> over the graph of <paramref name="root"/>.
    /// </summary>
    public static AuthorizationMcpAccessPolicy Create(string roleName, IInterceptorSubject root, params AuthorizationRole[] customRoles)
    {
        var policy = CreatePolicy(roleName, root, customRoles);
        return new(() => policy);
    }

    /// <summary>The authorization policy that <see cref="Create"/> wraps.</summary>
    public static AuthorizationPolicy CreatePolicy(string roleName, IInterceptorSubject root, params AuthorizationRole[] customRoles)
    {
        using var service = new AuthorizationService(root.Context, () => root);
        return AuthorizationDefinition.Create(
            [.. BuiltInRoles.All, TestRoles.AllowAll(), .. customRoles],
            SystemRules.Rules,
            AuthorizationActions.All,
            service.PathProvider,
            root,
            new HomeBlazeMemberTagProvider()).Compile([roleName]);
    }
}
