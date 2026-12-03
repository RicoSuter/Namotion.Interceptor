using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization;
using HomeBlaze.Services;
using HomeBlaze.Services.Display;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Automation;

/// <summary>
/// Decides which operations an automation may call and which properties it may write: what an automation never does, and
/// what its roles do not allow. A call needs <c>execute</c> on the operation and a write needs <c>write</c> on the
/// property, with the system rules of agents and MCP clients on top; roles that cannot be used, an empty list included,
/// allow nothing. The automation applies the same checks before each action, and the editor when it validates a
/// configuration and when it offers targets.
/// </summary>
public static class AutomationTargets
{
    /// <summary>Gets the policy of an automation with the roles now, and why they cannot be used, if so.</summary>
    /// <param name="automation">The automation whose authorization service compiles the policy.</param>
    /// <param name="roles">The roles, such as those of <see cref="Automation.Roles"/> or of an unsaved edit.</param>
    public static AuthorizationResult GetPermissions(Automation automation, IReadOnlyList<string> roles)
    {
        ArgumentNullException.ThrowIfNull(automation);
        return automation.AuthorizationService.GetPolicy(roles);
    }

    /// <summary>Gets whether an automation with the permissions may call the operation that the property holds.</summary>
    public static bool CanCall(RegisteredSubjectProperty property, AuthorizationResult permissions) =>
        property.TryGetMethodMetadata() is { Kind: MethodKind.Operation, RequiresConfirmation: false, RequiresUserInterface: false } &&
        permissions.Policy.IsAllowed(property, AuthorizationActions.Execute);

    /// <summary>Gets whether an automation with the permissions may write the property.</summary>
    public static bool CanWrite(RegisteredSubjectProperty property, AuthorizationResult permissions) =>
        property.TryGetMethodMetadata() is null && property.HasPublicSetter && !property.IsConfigurationProperty() &&
        permissions.Policy.IsAllowed(property, PermissionAction.Write);

    /// <summary>
    /// Gets why every action of the rules that calls an operation or writes a property is refused, or null when the roles
    /// can be used or no rule calls or writes anything.
    /// </summary>
    public static string? GetRolesError(AuthorizationResult permissions, IEnumerable<AutomationRule?> rules) =>
        permissions.Error is { } error && rules.Any(CallsOrWrites)
            ? $"The actions that call operations or write properties are refused: {DescribeRolesError(error)}"
            : null;

    /// <summary>
    /// Gets why an automation never calls the operation, starting with the path, or null; neither roles nor its enabled
    /// state are checked. <see cref="CanCall"/> applies the same rules.
    /// </summary>
    internal static string? CheckOperationNever(string path, MethodMetadata method)
    {
        if (method.Kind != MethodKind.Operation)
        {
            return $"{path} is a query, not an operation";
        }

        if (method.RequiresConfirmation)
        {
            return $"{path} requires confirmation by a person and cannot be called by an automation";
        }

        return method.RequiresUserInterface
            ? $"{path} can only be completed by a person at a user interface and cannot be called by an automation"
            : null;
    }

    /// <summary>
    /// Gets why an automation never writes the property, starting with the path, or null; roles are not checked.
    /// <see cref="CanWrite"/> applies the same rules.
    /// </summary>
    internal static string? CheckWriteNever(string path, RegisteredSubjectProperty property)
    {
        if (property.TryGetMethodMetadata() is not null)
        {
            return $"{path} is an operation; call it with an operation action";
        }

        if (!property.HasPublicSetter)
        {
            return $"{path} is read-only";
        }

        return property.IsConfigurationProperty() ? $"{path} is configuration, which an automation cannot change" : null;
    }

    /// <summary>
    /// Gets why the roles refuse calling or writing the target, starting with the path, or null; what an automation never
    /// does is not checked.
    /// </summary>
    internal static string? GetDenial(string path, RegisteredSubjectProperty property, AuthorizationResult permissions, bool isWrite)
    {
        if (permissions.Error is { } error)
        {
            return $"{path}: {DescribeRolesError(error)}";
        }

        var action = isWrite ? PermissionAction.Write : AuthorizationActions.Execute;
        if (permissions.Policy.IsAllowed(property, action))
        {
            return null;
        }

        // Explain is asked only for a denial, as it is meant for reports and costs more than IsAllowed.
        var decision = permissions.Policy.Explain(property, action);
        var verb = isWrite ? "writing" : "calling";
        if (decision.IsDeniedBySystem)
        {
            return $"{path}: the system rules deny {verb} it";
        }

        return decision.DeniedBy?.Name is { } deniedBy
            ? $"{path}: the role '{deniedBy}' denies {verb} it"
            : $"{path}: no role of the automation allows {verb} it";
    }

    private static string DescribeRolesError(string error) => $"the roles of the automation cannot be used: {error}";

    private static bool CallsOrWrites(AutomationRule? rule) =>
        rule?.Actions.Any(action => action is InvokeOperationAction or SetPropertyAction) == true;
}
