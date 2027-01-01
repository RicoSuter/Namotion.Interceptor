using Namotion.Interceptor.Mcp;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// Creates the graph tools agents may use.
/// </summary>
public interface IAgentToolSource
{
    /// <summary>
    /// Creates all graph tools; <paramref name="isReadOnly"/> blocks set_property and operations, and
    /// <paramref name="accessPolicy"/> decides per member and action what is readable for the tools and what they may change.
    /// </summary>
    IReadOnlyList<McpToolInfo> CreateTools(bool isReadOnly, IMcpAccessPolicy accessPolicy);

    /// <summary>
    /// Creates the check whether the tools of <paramref name="accessPolicy"/> read a property: get_property resolves the
    /// path of the property back to it.
    /// </summary>
    Func<RegisteredSubjectProperty, bool> CreateReadCheck(IMcpAccessPolicy accessPolicy);
}
