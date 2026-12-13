using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// Gets the MCP access policy of a set of roles from the <see cref="AuthorizationService"/>.
/// </summary>
internal static class McpAuthorization
{
    /// <summary>The role names of the clients of the external MCP server.</summary>
    public static IReadOnlyCollection<string> OperatorRoleNames { get; } = [BuiltInRoles.OperatorName];

    /// <summary>
    /// Gets the access policy of a client holding <paramref name="roleNames"/> from <paramref name="authorizationService"/>;
    /// <see cref="AuthorizationPolicy.DenyAll"/> when the roles do not compile.
    /// </summary>
    public static AuthorizationMcpAccessPolicy GetAccessPolicy(AuthorizationService authorizationService, IReadOnlyCollection<string> roleNames)
    {
        var policy = authorizationService.GetPolicy(roleNames).Policy;
        return new(() => policy);
    }
}
