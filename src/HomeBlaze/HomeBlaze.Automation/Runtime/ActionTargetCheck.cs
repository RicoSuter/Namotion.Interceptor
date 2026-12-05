using HomeBlaze.Authorization;
using HomeBlaze.Automation.Expressions;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Automation.Runtime;

/// <summary>
/// Checks the targets of actions while the editor validates a configuration, with the checks the actions run with: what
/// an automation never does, and what its roles do not allow. A target that does not resolve yet, such as a device that
/// is not loaded or a relative path of a rule that is not saved, is not checkable and passes; it is checked when the
/// action runs. While the roles cannot be used, for example before the custom roles are loaded, the roles are not checked
/// here either, and every call and write is refused when it runs.
/// </summary>
internal sealed class ActionTargetCheck
{
    private readonly SubjectPathResolver _resolver;
    private readonly AuthorizationResult _permissions;
    private readonly Func<string, AutomationRule> _getAnchor;

    /// <param name="resolver">Resolves the paths of the targets.</param>
    /// <param name="permissions">What the roles allow.</param>
    /// <param name="getAnchor">The subject that relative paths of the rule with the key start at.</param>
    public ActionTargetCheck(SubjectPathResolver resolver, AuthorizationResult permissions, Func<string, AutomationRule> getAnchor)
    {
        _resolver = resolver;
        _permissions = permissions;
        _getAnchor = getAnchor;
    }

    /// <summary>Gets why the action cannot run on its target, or null when it can or the target does not resolve yet.</summary>
    public string? Check(string ruleKey, AutomationAction action) => action switch
    {
        InvokeOperationAction invoke => CheckOperation(ruleKey, invoke.OperationPath),
        SetPropertyAction write => CheckWrite(ruleKey, write.PropertyPath),
        _ => null
    };

    private string? CheckOperation(string ruleKey, string path)
    {
        if (Resolve(ruleKey, path) is not { } property)
        {
            return null;
        }

        return property.TryGetMethodMetadata() is { } method
            ? AutomationTargets.CheckOperationNever(path, method) ?? CheckRoles(path, property, isWrite: false)
            : $"No operation at {path}";
    }

    private string? CheckWrite(string ruleKey, string path) =>
        Resolve(ruleKey, path) is { } property
            ? AutomationTargets.CheckWriteNever(path, property) ?? CheckRoles(path, property, isWrite: true)
            : null;

    // The roles are checked only when they can be used; otherwise the run refuses, with the reason.
    private string? CheckRoles(string path, RegisteredSubjectProperty property, bool isWrite) =>
        _permissions.Error is null ? AutomationTargets.GetDenial(path, property, _permissions, isWrite) : null;

    private RegisteredSubjectProperty? Resolve(string ruleKey, string path) =>
        string.IsNullOrWhiteSpace(path) ? null : _resolver.ResolveTarget(path, _getAnchor(ruleKey));
}
