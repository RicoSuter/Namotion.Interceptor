using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;

namespace HomeBlaze.AI.Components;

/// <summary>
/// Builds the tools of the agent edit form and settings: the graph tools its roles give it, read-only, and the web tool
/// switches, with the warning for an agent that reads the web.
/// </summary>
internal static class AgentToolOptions
{
    /// <summary>The warning for an agent with a web tool whose roles only read, leaving out the opt-in tag <c>secret</c>, which nobody reads.</summary>
    public const string ReadingWarning =
        "This agent reads the web. Text from the web can make it send what it reads out, for example in a fetched address; " +
        "give it only the roles it needs to read.";

    /// <summary>
    /// The warning for an agent with a web tool whose roles may also write, run operations or read members with an
    /// opt-in tag other than <see cref="MemberTags.Secret"/>.
    /// </summary>
    public const string ActingWarning =
        "This agent reads the web and may change things or read sensitive data. Text from the web can make it act or send " +
        "data out; give it fewer roles when it does not need to act.";

    private const string NotOfferedDescription = "Not offered by the provider.";

    // Operator-facing summaries; the MCP descriptions are written for the model and are long.
    private static readonly Dictionary<string, string> Summaries = new(StringComparer.Ordinal)
    {
        ["browse"] = "Browses the subject tree and reads the properties of subjects.",
        ["search"] = "Finds subjects by type, title or path.",
        [HomeBlazeMarkdownSearchToolProvider.SearchMarkdownToolName] = "Finds text in Markdown pages and documents.",
        ["get_property"] = "Reads a single property value.",
        ["list_types"] = "Lists the known types and interfaces, so subjects can be found by capability.",
        ["list_methods"] = "Lists the operations and queries a subject offers.",
        [HomeBlazeMcpToolProvider.InvokeQueryToolName] = "Calls read-only query methods, for example to read Markdown pages.",
        [AgentToolNames.HistoryToolName] = "Reads the recorded history of property values.",
        [HomeBlazeMcpToolProvider.InvokeOperationToolName] = "Runs operations on subjects, such as switching a device or sending a notification.",
        [AgentToolNames.SetPropertyToolName] = "Writes property values of subjects.",
        [HomeBlazeMarkdownToolProvider.EditMarkdownToolName] = "Replaces a passage of a Markdown page or document.",
        [HomeBlazeMarkdownToolProvider.WriteMarkdownToolName] = "Replaces the whole text of a Markdown page or document."
    };

    /// <summary>
    /// Lists the graph tools that <paramref name="policy"/> gives an agent, see <see cref="AgentToolNames.Derive"/>, in
    /// their order; update_memory is left out.
    /// </summary>
    public static IReadOnlyList<AgentToolOption> CreateGraphOptions(AuthorizationPolicy policy) =>
        AgentToolNames.Derive(policy, webTools: [])
            .Where(name => name != AgentMemory.ToolName)
            .Select(name => new AgentToolOption(
                name,
                Summaries.GetValueOrDefault(name),
                IsOffered: true,
                CanChangeState: AgentToolNames.StateChangingTools.Contains(name),
                ChangesPages: HomeBlazeMarkdownToolProvider.ToolNames.Contains(name)))
            .ToList();

    /// <summary>
    /// Lists a switch per web tool, see <see cref="AgentBackendTool.WebTools"/>, each offered, and marked as loading web
    /// content, when <paramref name="supportedTools"/>, the backend tools of the selected provider, has it.
    /// </summary>
    public static IReadOnlyList<AgentToolOption> CreateWebOptions(IReadOnlyList<AgentBackendTool>? supportedTools) =>
        AgentBackendTool.WebTools
            .Select(tool =>
            {
                var isOffered = supportedTools?.Any(supported => supported.Name == tool.Name) == true;
                return new AgentToolOption(
                    tool.Name, isOffered ? tool.Summary : NotOfferedDescription, isOffered, CanChangeState: false, LoadsWebContent: isOffered);
            })
            .ToList();

    /// <summary>
    /// Gets the warning for an agent whose <paramref name="webTools"/> include a web tool: <see cref="ActingWarning"/>
    /// when <paramref name="policy"/> may allow writing, running an operation or reading a member with an opt-in tag
    /// other than <see cref="MemberTags.Secret"/>, else <see cref="ReadingWarning"/>; null without a web tool.
    /// </summary>
    public static string? GetWebWarning(AuthorizationPolicy policy, IEnumerable<string> webTools)
    {
        if (!webTools.Any(IsWebTool))
        {
            return null;
        }

        var mayAct =
            policy.MayAllow(PermissionAction.Write) ||
            policy.MayAllow(AuthorizationActions.Execute, MemberTags.Operation) ||
            // A rule naming secret reads nothing, as the system rules deny reading secrets to everyone.
            MemberTags.OptIn.Any(tag => tag != MemberTags.Secret && policy.MayAllow(PermissionAction.Read, tag));
        return mayAct ? ActingWarning : ReadingWarning;
    }

    private static bool IsWebTool(string name) => AgentBackendTool.WebTools.Any(tool => tool.Name == name);
}
