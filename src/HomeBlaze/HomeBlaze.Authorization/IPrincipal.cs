namespace HomeBlaze.Authorization;

/// <summary>
/// A principal that holds roles. A subject in the graph that implements it is found by
/// <see cref="AuthorizationService.GetPrincipalsNaming"/>; the system rules deny every action on agents, see
/// <see cref="IAgentPrincipal"/>.
/// </summary>
public interface IPrincipal
{
    /// <summary>Gets the names of the roles the principal holds.</summary>
    IReadOnlyCollection<string> Roles { get; }
}
