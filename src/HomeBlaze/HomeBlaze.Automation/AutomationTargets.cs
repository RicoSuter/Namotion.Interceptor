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
/// property, of a subject the automation may see, with the system rules of non-human principals on top; roles that cannot
/// be used, an empty list included, allow nothing. The automation applies the same checks before each action, and the
/// editor when it validates a configuration and when it offers targets.
/// </summary>
public static class AutomationTargets
{
    /// <summary>
    /// Gets the permissions of an automation with the roles now, a non-human principal; <see cref="PrincipalPermissions.Error"/>
    /// says why the roles cannot be used, if so.
    /// </summary>
    /// <param name="automation">The automation whose authorization service compiles the policy.</param>
    /// <param name="roles">The roles, such as those of <see cref="Automation.Roles"/> or of an unsaved edit.</param>
    public static PrincipalPermissions GetPermissions(Automation automation, IReadOnlyList<string> roles)
    {
        ArgumentNullException.ThrowIfNull(automation);
        return GetPermissions(automation.AuthorizationService, roles);
    }

    internal static PrincipalPermissions GetPermissions(AuthorizationService authorizationService, IReadOnlyCollection<string> roles) =>
        PrincipalPermissions.Create(authorizationService, roles, PrincipalKind.NonHuman);

    /// <summary>
    /// Gets whether an automation with the permissions may call the operation that the property holds: never one that
    /// requires confirmation or a user interface, whatever the roles allow; otherwise as the roles allow.
    /// </summary>
    public static bool CanCall(RegisteredSubjectProperty property, PrincipalPermissions permissions) =>
        property.TryGetMethodMetadata() is { Kind: MethodKind.Operation, RequiresConfirmation: false, RequiresUserInterface: false } &&
        permissions.CanInvoke(property);

    /// <summary>
    /// Gets whether an automation with the permissions may write the property: never an operation, a read-only property
    /// or configuration, whatever the roles allow; otherwise as the roles allow.
    /// </summary>
    public static bool CanWrite(RegisteredSubjectProperty property, PrincipalPermissions permissions) =>
        property.TryGetMethodMetadata() is null && property.HasPublicSetter && !property.IsConfigurationProperty() &&
        permissions.CanWrite(property);

    /// <summary>
    /// Gets why every action of the rules that calls an operation or writes a property is refused, or null when the roles
    /// can be used or no rule calls or writes anything.
    /// </summary>
    public static string? GetRolesError(PrincipalPermissions permissions, IEnumerable<AutomationRule?> rules)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        return permissions.Error is { } error && rules.Any(CallsOrWrites)
            ? $"The actions that call operations or write properties are refused: {DescribeRolesError(error)}"
            : null;
    }

    /// <summary>
    /// Gets why an automation may not call the operation or write the property at the path, starting with the path, or
    /// null. Always what an automation never does, whatever its roles allow, as <see cref="CanCall"/> and
    /// <see cref="CanWrite"/> decide it; with <paramref name="checkEnabled"/> also a disabled operation, and with
    /// <paramref name="checkRoles"/> also what the roles refuse.
    /// </summary>
    internal static string? GetRefusal(
        string path, RegisteredSubjectProperty member, PrincipalPermissions permissions, bool isWrite, bool checkRoles, bool checkEnabled = false) =>
        isWrite ? GetWriteRefusal(path, member, permissions, checkRoles) : GetCallRefusal(path, member, permissions, checkRoles, checkEnabled);

    private static string? GetWriteRefusal(string path, RegisteredSubjectProperty member, PrincipalPermissions permissions, bool checkRoles)
    {
        if (DescribeWriteNever(path, member) is { } never)
        {
            return never;
        }

        return checkRoles && !permissions.CanWrite(member) ? GetDenial(path, member, permissions, PermissionAction.Write) : null;
    }

    private static string? GetCallRefusal(
        string path, RegisteredSubjectProperty member, PrincipalPermissions permissions, bool checkRoles, bool checkEnabled)
    {
        if (member.TryGetMethodMetadata() is not { } method)
        {
            return $"No operation at {path}";
        }

        // The system rules deny these calls as well; checked first, so that they stay refused whatever the policy allows
        // and the refusal says the actual reason.
        if (DescribeCallNever(path, method) is { } never)
        {
            return never;
        }

        if (checkEnabled && !member.IsMethodEnabled())
        {
            return $"{path} is disabled";
        }

        return checkRoles && !permissions.CanInvoke(member) ? GetDenial(path, member, permissions, AuthorizationActions.Execute) : null;
    }

    /// <summary>
    /// Creates the check of the targets of a configuration's actions, which gets why an action of the rule with the key
    /// cannot run on its target, or null. A target that does not resolve yet, such as a device that is not loaded or a
    /// relative path of a rule that is not saved, is not checkable and passes; it is checked when the action runs. While
    /// the roles cannot be used, the roles are not checked either, and every call and write is refused when it runs.
    /// </summary>
    internal static Func<string, AutomationAction, string?> CreateTargetCheck(Automation automation, PrincipalPermissions permissions) =>
        (ruleKey, action) => action switch
        {
            InvokeOperationAction invoke => CheckTarget(automation, permissions, ruleKey, invoke.OperationPath, isWrite: false),
            SetPropertyAction write => CheckTarget(automation, permissions, ruleKey, write.PropertyPath, isWrite: true),
            _ => null
        };

    private static string? CheckTarget(Automation automation, PrincipalPermissions permissions, string ruleKey, string path, bool isWrite) =>
        AutomationPreview.ResolveTarget(automation, ruleKey, path) is { } member
            ? GetRefusal(path, member, permissions, isWrite, checkRoles: permissions.Error is null)
            : null;

    private static string? DescribeCallNever(string path, MethodMetadata method)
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

    private static string? DescribeWriteNever(string path, RegisteredSubjectProperty property)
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

    // Asked only once the permissions refused the target; Explain is meant for reports and costs more than the answer.
    private static string GetDenial(string path, RegisteredSubjectProperty member, PrincipalPermissions permissions, PermissionAction action)
    {
        if (permissions.Error is { } error)
        {
            return $"{path}: {DescribeRolesError(error)}";
        }

        var decision = permissions.Policy.Explain(member, action);
        var verb = action == PermissionAction.Write ? "writing" : "calling";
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
