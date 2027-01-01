namespace HomeBlaze.Authorization;

/// <summary>
/// An agent: a principal on which the system rules deny every action to agents, automations, MCP clients and visitors, so
/// that none of them reaches the chat, memory or roles of an agent. Every member of an agent that is not configuration
/// carries the opt-in tag <see cref="MemberTags.AgentChat"/>. Who reaches other principals, such as automations, is left
/// to the roles.
/// </summary>
public interface IAgentPrincipal : IPrincipal;
