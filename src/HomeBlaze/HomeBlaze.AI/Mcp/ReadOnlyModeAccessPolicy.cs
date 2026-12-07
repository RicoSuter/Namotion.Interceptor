using HomeBlaze.Authorization;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// The access policy of tools in read-only mode: decides as <paramref name="inner"/>, but denies the write and edit
/// actions (compared ignoring case) and every write of metadata.
/// </summary>
/// <param name="inner">The policy that decides about everything but changes.</param>
internal sealed class ReadOnlyModeAccessPolicy(IMcpAccessPolicy inner) : IMcpMetadataAccessPolicy
{
    /// <inheritdoc />
    public bool IsAllowed(RegisteredSubjectProperty member, string action) =>
        !string.Equals(action, McpAccessActions.Write, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(action, AuthorizationActions.Edit.Name, StringComparison.OrdinalIgnoreCase) &&
        inner.IsAllowed(member, action);

    /// <inheritdoc />
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => false;
}
