namespace HomeBlaze.Authorization;

/// <summary>
/// A subject in the graph that holds roles in its configuration, such as an agent or an automation. It is found by
/// <see cref="AuthorizationService.GetPrincipals"/>; the role store validates role changes against its roles, refuses to
/// delete a role it names, and renames a role in it by setting <see cref="Roles"/> and writing its configuration. The
/// system rules deny agents, automations, MCP clients and visitors every action on agents, see
/// <see cref="IAgentPrincipal"/>.
/// </summary>
public interface IPrincipal
{
    /// <summary>Gets or sets the names of the roles the principal holds; replaced as a whole, never changed in place.</summary>
    string[] Roles { get; set; }
}
