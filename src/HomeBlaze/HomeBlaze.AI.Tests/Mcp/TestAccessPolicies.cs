using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>
/// Access policies of principals, compiled as the authorization service compiles them, with the system rules,
/// and decided by <see cref="PrincipalPermissions"/>.
/// </summary>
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
    /// Creates the access policy of a principal holding <paramref name="roleName"/> of the built-in roles and
    /// <paramref name="customRoles"/> over the graph of <paramref name="root"/>.
    /// </summary>
    public static AuthorizationMcpAccessPolicy Create(string roleName, IInterceptorSubject root, params AuthorizationRole[] customRoles)
    {
        var permissions = CreatePermissions(roleName, root, PrincipalKind.NonHuman, customRoles);
        return new(() => permissions);
    }

    /// <summary>
    /// Creates the permissions of a principal of <paramref name="kind"/> holding <paramref name="roleName"/> of the built-in
    /// roles and <paramref name="customRoles"/> over the graph of <paramref name="root"/>, whose context then also holds an
    /// <see cref="Authorization"/> subject with the custom roles.
    /// </summary>
    public static PrincipalPermissions CreatePermissions(
        string roleName, IInterceptorSubject root, PrincipalKind kind, params AuthorizationRole[] customRoles)
    {
        if (customRoles.Length > 0)
        {
            AddRoles(root, customRoles);
        }

        // The service observes the graph until the test's context ends; it is not disposed.
        var service = new AuthorizationService(root.Context, () => root);
        return PrincipalPermissions.Create(service, [roleName], kind, isAdministrator: false);
    }

    // Only one Authorization subject is allowed, so the roles go to the one the graph has, next to its own.
    private static void AddRoles(IInterceptorSubject root, AuthorizationRole[] customRoles)
    {
        var authorization = root.Context.GetService<ISubjectRegistry>().KnownSubjects.Keys
            .OfType<Authorization.Authorization>().SingleOrDefault() ?? new Authorization.Authorization(root.Context);
        var existingRoles = authorization.Roles
            .Where(entry => !entry.Value.IsBuiltIn && customRoles.All(role => role.Name != entry.Key))
            .Select(entry => new AuthorizationRole
            {
                Name = entry.Key,
                Includes = [.. entry.Value.Includes],
                Allow = [.. entry.Value.Allow],
                Deny = [.. entry.Value.Deny]
            });
        authorization.ReplaceRoles([.. existingRoles, .. customRoles]);
    }
}
