using HomeBlaze.AI.Agents;
using HomeBlaze.Authorization;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;

namespace HomeBlaze.Authentication.Blazor.Tests;

/// <summary>Creates agents that are never started, for the permissions of their members.</summary>
public static class PermissionsTestAgent
{
    /// <summary>Creates an agent with services without tools or an endpoint.</summary>
    public static LlmAgent Create(AuthorizationService authorizationService) =>
        new(new AgentServices(new NoTools(), new AgentTurnTokenRegistry(), new NoEndpoint(), TimeProvider.System, authorizationService),
            NullLogger<LlmAgent>.Instance);

    private sealed class NoTools : IAgentToolSource
    {
        public IReadOnlyList<McpToolInfo> CreateTools(IMcpAccessPolicy accessPolicy) => [];
    }

    private sealed class NoEndpoint : IAgentEndpointAddress
    {
        public Uri? GetAgentEndpoint() => null;
    }
}
