using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.AI.Agents;

/// <summary>
/// The tool names of an agent's turns, derived from the policy of its roles, see <see cref="Derive"/>, which
/// <see cref="AgentToolSet.Create"/> takes.
/// </summary>
public static class AgentToolNames
{
    /// <summary>The graph tools that only read members, which <see cref="Derive"/> gives roles that may read.</summary>
    public static readonly IReadOnlyList<string> ReadTools =
    [
        "browse", "search", HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName, "get_property", "list_types", "list_methods"
    ];

    /// <summary>The graph tool that reads the history of properties.</summary>
    public const string HistoryToolName = "get_property_history";

    /// <summary>The graph tool that writes properties.</summary>
    public const string SetPropertyToolName = "set_property";

    /// <summary>The graph tools that run operations, which <see cref="Derive"/> gives roles that may run one.</summary>
    public static readonly IReadOnlyList<string> OperationTools =
    [
        HomeBlazeMcpToolProvider.InvokeOperationToolName,
        HomeBlazeMarkdownToolProvider.EditMarkdownToolName,
        HomeBlazeMarkdownToolProvider.WriteMarkdownToolName
    ];

    /// <summary>The graph tools that can change state: devices, notifications or pages.</summary>
    public static readonly IReadOnlyList<string> StateChangingTools =
    [
        HomeBlazeMcpToolProvider.InvokeOperationToolName,
        SetPropertyToolName,
        .. HomeBlazeMarkdownToolProvider.ToolNames
    ];

    /// <summary>
    /// Derives the tool names of a turn from the policy of the agent's roles: the <see cref="ReadTools"/> when it may allow
    /// read, invoke_query when it may allow executing a query, get_property_history when it may allow history,
    /// set_property when it may allow write and the <see cref="OperationTools"/> when it may allow executing an
    /// operation, see <see cref="AuthorizationPolicy.MayAllow"/>; then update_memory and the web tools among
    /// <paramref name="webTools"/>, see <see cref="AgentBackendTool.WebTools"/>. create_markdown is never derived. Each
    /// call still asks the policy per member, so a tool may be offered where its call is refused.
    /// </summary>
    public static IReadOnlyList<string> Derive(AuthorizationPolicy policy, IReadOnlyCollection<string> webTools)
    {
        var tools = new List<string>(ReadTools.Count + OperationTools.Count + 6);
        if (policy.MayAllow(PermissionAction.Read))
        {
            tools.AddRange(ReadTools);
        }

        if (policy.MayAllow(AuthorizationActions.Execute, MemberTags.Query))
        {
            tools.Add(HomeBlazeMcpToolProvider.InvokeQueryToolName);
        }

        if (policy.MayAllow(AuthorizationActions.History))
        {
            tools.Add(HistoryToolName);
        }

        if (policy.MayAllow(PermissionAction.Write))
        {
            tools.Add(SetPropertyToolName);
        }

        if (policy.MayAllow(AuthorizationActions.Execute, MemberTags.Operation))
        {
            tools.AddRange(OperationTools);
        }

        tools.Add(AgentMemory.ToolName);
        foreach (var webTool in AgentBackendTool.WebTools)
        {
            if (webTools.Contains(webTool.Name))
            {
                tools.Add(webTool.Name);
            }
        }

        return tools;
    }

    /// <summary>Whether at least one Markdown tool is among the tool names of a turn.</summary>
    public static bool HasMarkdownTool(IReadOnlyCollection<string> tools) =>
        HomeBlazeMarkdownToolProvider.ToolNames.Any(tools.Contains);

    /// <summary>
    /// Whether the graph tools of a turn with these tool names must run in read-only mode, i.e. none of the
    /// <see cref="StateChangingTools"/> is among them.
    /// </summary>
    public static bool IsReadOnly(IReadOnlyCollection<string> tools) =>
        !StateChangingTools.Any(tools.Contains);
}
