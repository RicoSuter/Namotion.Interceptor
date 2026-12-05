using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// The access policy of tools in read-only mode: decides as <paramref name="inner"/>, but denies every write, also of
/// metadata. A query needs <c>execute</c>, so that action stays as <paramref name="inner"/> decides it; the tools
/// themselves leave out the operations in this mode.
/// </summary>
/// <param name="inner">The policy that decides about everything but writes.</param>
internal sealed class ReadOnlyModeAccessPolicy(IMcpAccessPolicy inner) : IMcpMetadataAccessPolicy
{
    /// <inheritdoc />
    public bool IsAllowed(RegisteredSubjectProperty member, string action) =>
        !string.Equals(action, McpAccessActions.Write, StringComparison.OrdinalIgnoreCase) && inner.IsAllowed(member, action);

    /// <inheritdoc />
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => false;
}
