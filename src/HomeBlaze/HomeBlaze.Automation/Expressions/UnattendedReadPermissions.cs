using System.Runtime.CompilerServices;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Automation.Expressions;

/// <summary>
/// The permissions that automations read values and resolve paths with, whatever their roles: those of a non-human
/// principal holding <see cref="BuiltInRoles.ReaderName"/>, so every value except what the system rules of non-human
/// principals deny, such as secrets, see <see cref="SystemRules.For"/>. One instance per authorization service, which
/// follows its policies. Thread-safe.
/// </summary>
internal sealed class UnattendedReadPermissions : IUserPermissions
{
    private static readonly string[] Roles = [BuiltInRoles.ReaderName];
    private static readonly ConditionalWeakTable<AuthorizationService, UnattendedReadPermissions> Instances = new();
    private static readonly Lock CreateLock = new();

    private readonly AuthorizationService _authorizationService;

    // Incremented on every change of the policies; permissions taken at an older count are taken again.
    private int _policiesVersion;
    private Current? _current;

    private UnattendedReadPermissions(AuthorizationService authorizationService)
    {
        _authorizationService = authorizationService;
        authorizationService.PoliciesChanged += OnPoliciesChanged;
    }

    /// <summary>Gets the permissions of the authorization service of the automation, see <see cref="For(AuthorizationService)"/>.</summary>
    public static UnattendedReadPermissions For(Automation automation) => For(automation.AuthorizationService);

    /// <summary>Gets the permissions of the authorization service, the same instance for every caller.</summary>
    public static UnattendedReadPermissions For(AuthorizationService authorizationService)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);

        if (Instances.TryGetValue(authorizationService, out var permissions))
        {
            return permissions;
        }

        // Locked, so that only the instance kept subscribes to the policies.
        lock (CreateLock)
        {
            if (!Instances.TryGetValue(authorizationService, out permissions))
            {
                permissions = new UnattendedReadPermissions(authorizationService);
                Instances.Add(authorizationService, permissions);
            }

            return permissions;
        }
    }

    /// <inheritdoc />
    public bool CanRead(RegisteredSubjectProperty member) => GetPermissions().CanRead(member);

    /// <inheritdoc />
    public object? GetValue(RegisteredSubjectProperty member) => GetPermissions().GetValue(member);

    /// <inheritdoc />
    public bool CanWrite(RegisteredSubjectProperty member) => GetPermissions().CanWrite(member);

    /// <inheritdoc />
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => GetPermissions().CanWriteMetadata(subject, propertyName);

    /// <inheritdoc />
    public bool CanInvoke(RegisteredSubjectProperty member) => GetPermissions().CanInvoke(member);

    /// <inheritdoc />
    public bool CanEdit(RegisteredSubjectProperty member) => GetPermissions().CanEdit(member);

    /// <inheritdoc />
    public bool CanAdminister(RegisteredSubjectProperty member) => GetPermissions().CanAdminister(member);

    /// <inheritdoc />
    public bool CanReadHistory(RegisteredSubjectProperty member) => GetPermissions().CanReadHistory(member);

    /// <inheritdoc />
    public bool IsVisible(RegisteredSubject subject) => GetPermissions().IsVisible(subject);

    /// <inheritdoc />
    public ActThroughResult GetActThrough(IReadOnlyCollection<string> roles) => GetPermissions().GetActThrough(roles);

    private PrincipalPermissions GetPermissions()
    {
        // Read before the policies, so that a change while taking them takes them again on the next call.
        var policiesVersion = Volatile.Read(ref _policiesVersion);
        var current = Volatile.Read(ref _current);
        if (current is not null && current.PoliciesVersion == policiesVersion)
        {
            return current.Permissions;
        }

        current = new Current(policiesVersion, AutomationTargets.GetPermissions(_authorizationService, Roles));
        Volatile.Write(ref _current, current);
        return current.Permissions;
    }

    private void OnPoliciesChanged() => Interlocked.Increment(ref _policiesVersion);

    private sealed class Current(int policiesVersion, PrincipalPermissions permissions)
    {
        public int PoliciesVersion { get; } = policiesVersion;

        public PrincipalPermissions Permissions { get; } = permissions;
    }
}
