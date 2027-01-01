namespace HomeBlaze.Authorization;

/// <summary>
/// The kind of principal a policy is compiled for, which selects its system rules, see <see cref="SystemDenyRules.For"/>.
/// </summary>
public enum PrincipalKind
{
    /// <summary>An agent, an automation or an MCP client.</summary>
    NonHuman,

    /// <summary>A signed-in person.</summary>
    Person,

    /// <summary>A visitor who is not signed in.</summary>
    Anonymous
}
