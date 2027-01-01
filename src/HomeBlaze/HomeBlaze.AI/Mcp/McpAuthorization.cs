using HomeBlaze.Authorization;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// Gets the MCP access policy of a set of roles from the <see cref="AuthorizationService"/>.
/// </summary>
internal static class McpAuthorization
{
    /// <summary>
    /// Gets the access policy of a client holding <paramref name="roleNames"/>, decided by the
    /// <see cref="PrincipalPermissions"/> of a <see cref="PrincipalKind.NonHuman"/> principal of the current snapshot of
    /// <paramref name="authorizationService"/>; they deny everything when the roles do not compile.
    /// </summary>
    public static AuthorizationMcpAccessPolicy GetAccessPolicy(AuthorizationService authorizationService, IReadOnlyCollection<string> roleNames)
    {
        var permissions = PrincipalPermissions.Create(authorizationService, roleNames, PrincipalKind.NonHuman, isAdministrator: false);
        return new(() => permissions);
    }
}
