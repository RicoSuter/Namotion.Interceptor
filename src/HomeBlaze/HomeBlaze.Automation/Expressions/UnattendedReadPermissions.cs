using System.Runtime.CompilerServices;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Automation.Expressions;

/// <summary>
/// The permissions that automations read values and resolve paths with, whatever their roles: every value, opt-in members
/// included, except what the system rules of non-human principals deny, such as secrets, the private details of users and
/// agents, see <see cref="PrincipalPermissions.CreateUnattendedReader"/> and <see cref="SystemRules.For"/>. They only
/// read: they never allow a write, a call or administration. One instance per authorization service, which follows its
/// policies. Thread-safe.
/// </summary>
internal sealed class UnattendedReadPermissions : IUserPermissions
{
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
    public bool IsFullAdministrator => false;

    /// <inheritdoc />
    public bool CanRead(RegisteredSubjectProperty member) => GetPermissions().CanRead(member);

    /// <inheritdoc />
    public bool CanRead(RegisteredSubject subject) => GetPermissions().CanRead(subject);

    /// <inheritdoc />
    public object? GetValue(RegisteredSubjectProperty member) => GetPermissions().GetValue(member);

    /// <inheritdoc />
    public bool CanWrite(RegisteredSubjectProperty member) => false;

    /// <inheritdoc />
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => false;

    /// <inheritdoc />
    public bool CanInvoke(RegisteredSubjectProperty member) => false;

    /// <inheritdoc />
    public bool CanAdminister(RegisteredSubjectProperty member) => false;

    /// <inheritdoc />
    public bool CanReadHistory(RegisteredSubjectProperty member) => GetPermissions().CanReadHistory(member);

    /// <summary>
    /// Gets the permissions that read only what both these permissions and <paramref name="viewer"/> read, so that a
    /// preview shown to the viewer holds no more than a run reads, and no more than the viewer may see. They show values
    /// as <paramref name="viewer"/> is shown them, an order of a container naming only the children both read, and never
    /// allow a write, a call or administration.
    /// </summary>
    public IUserPermissions IntersectWith(IUserPermissions viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        return new Intersection(this, viewer);
    }

    private PrincipalPermissions GetPermissions()
    {
        // Read before the policies, so that a change while taking them takes them again on the next call.
        var policiesVersion = Volatile.Read(ref _policiesVersion);
        var current = Volatile.Read(ref _current);
        if (current is not null && current.PoliciesVersion == policiesVersion)
        {
            return current.Permissions;
        }

        current = new Current(policiesVersion, PrincipalPermissions.CreateUnattendedReader(_authorizationService));
        Volatile.Write(ref _current, current);
        return current.Permissions;
    }

    private void OnPoliciesChanged() => Interlocked.Increment(ref _policiesVersion);

    private sealed class Current(int policiesVersion, PrincipalPermissions permissions)
    {
        public int PoliciesVersion { get; } = policiesVersion;

        public PrincipalPermissions Permissions { get; } = permissions;
    }

    private sealed class Intersection(UnattendedReadPermissions run, IUserPermissions viewer) : IUserPermissions
    {
        public bool IsFullAdministrator => false;

        public bool CanRead(RegisteredSubjectProperty member) => run.CanRead(member) && viewer.CanRead(member);

        public bool CanRead(RegisteredSubject subject) => run.CanRead(subject) && viewer.CanRead(subject);

        // The viewer's value, with an order of a container narrowed to the children both read.
        public object? GetValue(RegisteredSubjectProperty member) => ChildOrdering.FilterOrder(member, viewer.GetValue(member), this);

        public bool CanWrite(RegisteredSubjectProperty member) => false;

        public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => false;

        public bool CanInvoke(RegisteredSubjectProperty member) => false;

        public bool CanAdminister(RegisteredSubjectProperty member) => false;

        public bool CanReadHistory(RegisteredSubjectProperty member) => run.CanReadHistory(member) && viewer.CanReadHistory(member);
    }
}
