using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>The methods of a subject that the MCP tools offer.</summary>
internal static class ToolMethods
{
    /// <summary>
    /// Gets the methods of the subject that the tools list, ordered by position: every method, also one that is not
    /// browsable, except the operations that require a user interface and the methods that <see cref="GetRefusal"/>
    /// refuses.
    /// </summary>
    public static IEnumerable<MethodMetadata> Get(RegisteredSubject subject) =>
        subject.GetAllMethods(browsableOnly: false)
            .Where(static method => !method.RequiresUserInterface && GetRefusal(method.PropertyName) is null);

    // Refused by name on every subject, as the policy decides about members and not about what these methods read or
    // write: the metadata of other subjects, the names of hidden children, the events and logs of every subject, and the
    // values that the expressions of a page or a rule read.
    /// <summary>
    /// Gets why the tools refuse a method of this name to every client, whatever the access policy allows, or null when
    /// they do not refuse it.
    /// </summary>
    /// <param name="methodName">The registered name of the method.</param>
    public static string? GetRefusal(string methodName) => methodName switch
    {
        "SetMetadata" or "SetOrder" =>
            $"'{methodName}' cannot be called through MCP: metadata and the order of children are changed in the HomeBlaze UI.",
        "SearchMetadata" or "GetOrder" =>
            $"'{methodName}' cannot be called through MCP; read the metadata of a subject with get_property.",
        "ReadEvaluatedContent" =>
            $"'{methodName}' cannot be called through MCP; read the page with ReadRawContent and its values with get_property.",
        "GetRecentEvents" or "GetRecentLogs" =>
            $"'{methodName}' cannot be called through MCP: it shows the events and logs of every subject; read them in the HomeBlaze UI.",
        "TestNow" =>
            $"'{methodName}' cannot be called through MCP: it evaluates a rule against every value it reads; test the rule in the HomeBlaze UI.",
        _ => null
    };
}
