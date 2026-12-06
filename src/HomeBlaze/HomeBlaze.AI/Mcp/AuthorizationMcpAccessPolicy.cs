using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Mcp.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Mcp;

/// <summary>
/// The permissions of a principal as the access policy of the MCP tools: <c>read</c>, <c>write</c>, <c>execute</c> and
/// <c>history</c>, matched ignoring case, are answered by <see cref="IUserPermissions.CanRead"/>,
/// <see cref="IUserPermissions.CanWrite"/>, <see cref="IUserPermissions.CanInvoke"/> and
/// <see cref="IUserPermissions.CanReadHistory"/>; any other action is denied.
/// </summary>
public sealed class AuthorizationMcpAccessPolicy : IMcpMetadataAccessPolicy
{
    private readonly Func<IUserPermissions> _getPermissions;
    private readonly AsyncLocal<IUserPermissions?> _callPermissions = new();

    /// <param name="getPermissions">
    /// Gets the current permissions that decide: fetched once for a call that <see cref="BeginCall"/> starts, so that a
    /// change of roles applies from the next call and a call stays consistent, and fetched for every question outside a
    /// call.
    /// </param>
    public AuthorizationMcpAccessPolicy(Func<IUserPermissions> getPermissions)
    {
        ArgumentNullException.ThrowIfNull(getPermissions);
        _getPermissions = getPermissions;
    }

    /// <summary>
    /// Gets the permissions that decide: within a call that <see cref="BeginCall"/> started, the permissions fetched for
    /// it; otherwise the current ones, such as for a result that is enumerated after its call ended.
    /// </summary>
    public IUserPermissions Permissions => _callPermissions.Value ?? _getPermissions();

    /// <summary>
    /// Starts a tool call on the current async flow: fetches the current permissions once and decides the whole call with
    /// them, until the returned scope is disposed.
    /// </summary>
    internal IDisposable BeginCall()
    {
        var previous = _callPermissions.Value;
        _callPermissions.Value = _getPermissions();
        return new CallScope(_callPermissions, previous);
    }

    /// <inheritdoc />
    public bool IsAllowed(RegisteredSubjectProperty member, string action)
    {
        var permissions = Permissions;
        if (action.Equals(McpAccessActions.Read, StringComparison.OrdinalIgnoreCase))
        {
            return permissions.CanRead(member);
        }

        if (action.Equals(PermissionAction.Write.Name, StringComparison.OrdinalIgnoreCase))
        {
            return permissions.CanWrite(member);
        }

        if (action.Equals(AuthorizationActions.Execute.Name, StringComparison.OrdinalIgnoreCase))
        {
            return permissions.CanInvoke(member);
        }

        return action.Equals(AuthorizationActions.History.Name, StringComparison.OrdinalIgnoreCase) && permissions.CanReadHistory(member);
    }

    /// <inheritdoc />
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => Permissions.CanWriteMetadata(subject, propertyName);

    private sealed class CallScope(AsyncLocal<IUserPermissions?> callPermissions, IUserPermissions? previous) : IDisposable
    {
        public void Dispose() => callPermissions.Value = previous;
    }
}
