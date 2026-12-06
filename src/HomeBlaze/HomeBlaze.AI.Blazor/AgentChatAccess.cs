using HomeBlaze.AI.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;

namespace HomeBlaze.AI.Blazor;

/// <summary>
/// Decides who may chat with an agent. An agent shares one conversation, timeline and memory among everyone who chats
/// with it, so a person may chat only when they may act through the roles of the agent
/// (<see cref="IUserPermissions.GetActThrough"/>): the rule of <see cref="IRoleScopedSubject"/>, which the permissions
/// apply to the members the agent scopes.
/// </summary>
internal static class AgentChatAccess
{
    /// <summary>Gets why the user of <paramref name="permissions"/> may not chat with <paramref name="agent"/>, or null.</summary>
    public static string? GetRefusal(IUserPermissions permissions, LlmAgent agent)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(agent);

        var roles = ((IRoleScopedSubject)agent).ScopeRoles;
        var result = permissions.GetActThrough(roles);
        if (result.IsAllowed)
        {
            return null;
        }

        if (roles.Count == 0)
        {
            return "You can chat with this agent only if it has roles; ask a full administrator to assign them.";
        }

        // A refusal that names nothing missing stays a refusal.
        return result.GetRefusal(
                "You can chat with this agent only if you hold its roles. Missing:",
                "You can chat with this agent only if it holds your roles with deny rules, so that it cannot do what they deny you. Missing:") ??
            $"You can chat with this agent only if you hold its roles. Missing: {string.Join(", ", roles)}.";
    }
}
