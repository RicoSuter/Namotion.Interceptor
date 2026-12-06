using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>Access policies compiled as the authorization service compiles them, with the system rules.</summary>
internal static class TestAccessPolicies
{
    /// <summary>The policy of the external MCP server over the graph of <paramref name="root"/>.</summary>
    public static AuthorizationMcpAccessPolicy Everything(IInterceptorSubject root) => Create(BuiltInRoles.EverythingName, root);

    /// <summary>The policy of the default role of agents, operator, over the graph of <paramref name="root"/>.</summary>
    public static AuthorizationMcpAccessPolicy Operator(IInterceptorSubject root) => Create(BuiltInRoles.OperatorName, root);

    /// <summary>
    /// The policy of the built-in role agent, which an agent that changes pages gets, over the graph of
    /// <paramref name="root"/>.
    /// </summary>
    public static AuthorizationMcpAccessPolicy Agent(IInterceptorSubject root) => Create(BuiltInRoles.AgentName, root);

    /// <summary>
    /// Compiles the policy of the built-in roles and <paramref name="customRoles"/> for <paramref name="roleName"/> over
    /// the graph of <paramref name="root"/>.
    /// </summary>
    public static AuthorizationMcpAccessPolicy Create(string roleName, IInterceptorSubject root, params AuthorizationRole[] customRoles)
    {
        using var service = new AuthorizationService(root.Context, () => root);
        var policy = AuthorizationDefinition.Create(
            [.. BuiltInRoles.All, .. customRoles],
            SystemRules.For(PrincipalKind.NonHuman),
            AuthorizationActions.All,
            service.PathProvider,
            root,
            new HomeBlazeMemberTagProvider()).Compile([roleName]);
        return new(() => policy);
    }
}
