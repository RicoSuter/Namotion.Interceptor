using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Services;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>The methods of a subject that the MCP tools offer.</summary>
internal static class ToolMethods
{
    /// <summary>
    /// Gets the methods of the subject that the tools list, ordered by position: every method, also one that is not
    /// browsable, except the operations that require a user interface.
    /// </summary>
    public static IEnumerable<MethodMetadata> Get(RegisteredSubject subject) =>
        subject.GetAllMethods(browsableOnly: false).Where(static method => !method.RequiresUserInterface);
}
