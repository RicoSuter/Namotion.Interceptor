using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>
/// Access policies of non-human principals, compiled as the authorization service compiles them, with the system rules,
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
    /// <paramref name="customRoles"/> over the graph of <paramref name="root"/>, see <see cref="CompilePolicy"/>.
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

        // Observes the graph of the test for as long as the permissions are used, which the context ends.
        var service = new AuthorizationService(root.Context, () => root);
        return PrincipalPermissions.Create(service, [roleName], kind);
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

    /// <summary>
    /// Compiles the policy of a non-human principal with the built-in roles and <paramref name="customRoles"/> for
    /// <paramref name="roleName"/> over the graph of <paramref name="root"/>.
    /// </summary>
    public static AuthorizationPolicy CompilePolicy(string roleName, IInterceptorSubject root, params AuthorizationRole[] customRoles)
    {
        using var service = new AuthorizationService(root.Context, () => root);
        return AuthorizationDefinition.Create(
            [.. BuiltInRoles.All, .. customRoles],
            SystemRules.For(PrincipalKind.NonHuman),
            AuthorizationActions.All,
            service.PathProvider,
            root,
            new HomeBlazeMemberTagProvider()).Compile([roleName]);
    }
}
