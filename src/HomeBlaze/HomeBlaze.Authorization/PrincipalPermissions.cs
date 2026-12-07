using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization;

/// <summary>
/// What a principal may see and do, decided with the policy of its roles and kind from one authorization snapshot: people,
/// visitors, agents, the <c>/mcp</c> client and automations. The rules that make a full administrator and that show a person
/// the users they may administer apply to <see cref="PrincipalKind.Person"/> only. The system rules already refuse
/// administration, and agents with their role-scoped members, to non-human principals. Its answers never change; the
/// answers about subjects and members it remembers follow <see cref="AuthorizationService.GraphVersion"/>. Thread-safe.
/// </summary>
public sealed class PrincipalPermissions : IUserPermissions
{
    // The property name of Authorization.AddUserAsync, which method properties register without the suffix.
    private const string AddUserMemberName = "AddUser";

    private readonly AuthorizationService _authorizationService;

    private readonly PrincipalPolicy _principal;

    private readonly AuthorizationPolicy _policy;

    private readonly bool _isPerson;

    // Replaced when the graph version grew, never by an older one and never set back to null; a reader of an older
    // version decides without it.
    private DecisionMemo<RegisteredSubject>? _visibleMemo;
    private DecisionMemo<RegisteredSubjectProperty>? _readMemo;

    // Created when first needed: only a principal with roles with deny rules asks for the closure of other roles.
    private ConditionalWeakTable<IReadOnlyCollection<string>, StrongBox<ActThroughResult>>? _actThroughResults;

    internal PrincipalPermissions(AuthorizationService authorizationService, PrincipalPolicy principal)
    {
        _authorizationService = authorizationService;
        _principal = principal;
        _policy = principal.Policy;
        _isPerson = principal.Kind == PrincipalKind.Person;
    }

    /// <summary>The policy of the principal, see <see cref="PrincipalPolicy.Policy"/>.</summary>
    public AuthorizationPolicy Policy => _policy;

    /// <summary>Why the roles do not compile into a policy, or null, see <see cref="PrincipalPolicy.Error"/>.</summary>
    public string? Error => _principal.Error;

    /// <summary>Whether the principal is a full administrator, see <see cref="PrincipalPolicy.IsFullAdministrator"/>.</summary>
    public bool IsFullAdministrator => _principal.IsFullAdministrator;

    /// <summary>The roles of the principal with deny rules, see <see cref="PrincipalPolicy.RolesWithDenyRules"/>.</summary>
    public IReadOnlySet<string> RolesWithDenyRules => _principal.RolesWithDenyRules;

    /// <summary>
    /// Gets the permissions of a principal of <paramref name="kind"/> holding <paramref name="roles"/>, all from the
    /// <see cref="PrincipalPolicy"/> of the current snapshot, which holds them; they deny everything when the roles do not
    /// compile.
    /// </summary>
    /// <remarks>
    /// Every caller with the same roles and kind gets the same instance until the roles or the authorization change, so
    /// they share what it remembers.
    /// </remarks>
    public static PrincipalPermissions Create(
        AuthorizationService authorizationService, IReadOnlyCollection<string> roles, PrincipalKind kind)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);

        return authorizationService.GetPrincipal(roles, kind).GetPermissions(authorizationService);
    }

    /// <summary>Gets the role closure of <paramref name="roles"/>, see <see cref="PrincipalPolicy.GetRoleClosure"/>.</summary>
    public IReadOnlySet<string> GetRoleClosure(IReadOnlyCollection<string> roles) => _principal.GetRoleClosure(roles);

    /// <summary>
    /// Gets the value of the member as the principal is shown it: the order in the metadata of a folder and its
    /// <c>ChildOrder</c> name only the children the principal is shown through the member of the folder that holds them.
    /// </summary>
    public object? GetValue(RegisteredSubjectProperty member) => ChildOrdering.FilterOrder(member, member.GetValue(), this);

    /// <inheritdoc />
    public ActThroughResult GetActThrough(IReadOnlyCollection<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);

        if (roles.Count == 0)
        {
            return IsFullAdministrator ? ActThroughResult.Allowed : ActThroughResult.Refuse([]);
        }

        // Only a principal with roles with deny rules needs the closure of the others, which is worth remembering; only
        // an immutable set can be remembered by reference, such as the scope roles of an agent.
        if (_principal.RolesWithDenyRules.Count == 0 || roles is not ImmutableArray<string>)
        {
            return DecideActThrough(roles);
        }

        var remembered = LazyInitializer.EnsureInitialized(ref _actThroughResults);
        if (!remembered.TryGetValue(roles, out var result))
        {
            result = new StrongBox<ActThroughResult>(DecideActThrough(roles));
            remembered.AddOrUpdate(roles, result);
        }

        return result.Value;
    }

    private ActThroughResult DecideActThrough(IReadOnlyCollection<string> roles)
    {
        var missingRoles = IsFullAdministrator ? [] : GetMissingRoles(roles);
        var missingRolesWithDenyRules = _principal.RolesWithDenyRules.Count == 0
            ? []
            : RoleDelegation.GetMissingRolesWithDenyRules(_principal.RolesWithDenyRules, _principal.GetRoleClosure(roles));
        return new ActThroughResult(missingRoles.Count == 0 && missingRolesWithDenyRules.Count == 0, missingRoles, missingRolesWithDenyRules);
    }

    private IReadOnlyList<string> GetMissingRoles(IReadOnlyCollection<string> roles)
    {
        var roleClosure = _principal.RoleClosure;
        List<string>? missing = null;
        foreach (var role in roles)
        {
            if (!roleClosure.Contains(role))
            {
                (missing ??= []).Add(role);
            }
        }

        return missing ?? [];
    }

    /// <summary>
    /// Whether the member may be read: as the policy allows, or a member of a user the person may administer; never a
    /// member that its subject shares only with people who may act through its roles, see <see cref="IRoleScopedSubject"/>;
    /// and the subject is visible, see <see cref="IsVisible"/>.
    /// </summary>
    /// <remarks>Remembered per member until <see cref="AuthorizationService.GraphVersion"/> changes.</remarks>
    public bool CanRead(RegisteredSubjectProperty member) =>
        // The scope roles of a subject are a value, which the graph version does not follow, so they are not remembered.
        IsSharedWithPrincipal(member) &&
        Remember(ref _readMemo, member, static (permissions, readMember) => permissions.DecideCanRead(readMember)) &&
        IsVisible(member.Parent);

    private bool DecideCanRead(RegisteredSubjectProperty member) => _policy.CanRead(member) || IsAdministeredUserMember(member);

    /// <summary>
    /// Whether the member may be written: never when its subject is not visible, see <see cref="IsVisible"/>; a
    /// configuration member when it may be administered, see <see cref="CanAdminister"/>, any other as the policy allows;
    /// both within the scope of <see cref="IRoleScopedSubject"/>.
    /// </summary>
    public bool CanWrite(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) &&
        IsSharedWithPrincipal(member) &&
        (member.IsConfigurationProperty() ? CanAdminister(member) : _policy.CanWrite(member));

    /// <summary>
    /// Whether the metadata may be written, decided as <see cref="CanWrite"/> decides about the member that holds it, also
    /// while there is none, see <see cref="MetadataAuthorization.CanWriteMetadata"/>. False when there can be no such
    /// metadata, and when the subject is not visible, see <see cref="IsVisible"/>.
    /// </summary>
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) =>
        IsVisible(subject) &&
        _policy.CanWriteMetadata(subject, propertyName) &&
        IsSharedWithPrincipal(subject.Subject, MetadataValues.GetMemberName(propertyName));

    /// <summary>
    /// Whether the history of the member may be read: the member may be read, see <see cref="CanRead"/>, and the policy
    /// allows its history, or it is a member of a user the person may administer.
    /// </summary>
    public bool CanReadHistory(RegisteredSubjectProperty member) =>
        CanRead(member) && (_policy.IsAllowed(member, AuthorizationActions.History) || IsAdministeredUserMember(member));

    /// <summary>
    /// Whether the subject is visible: as the policy allows, or a user of whom the person may administer a member and
    /// whose parent the policy shows through a readable property.
    /// </summary>
    /// <remarks>Remembered per subject until <see cref="AuthorizationService.GraphVersion"/> changes.</remarks>
    public bool IsVisible(RegisteredSubject subject) =>
        Remember(ref _visibleMemo, subject, static (permissions, visibleSubject) => permissions.DecideIsVisible(visibleSubject));

    private bool DecideIsVisible(RegisteredSubject subject) => _policy.IsVisible(subject) || IsVisibleAdministeredUser(subject);

    // Answers from the memo of the current graph version, deciding and remembering on a miss.
    private bool Remember<TKey>(ref DecisionMemo<TKey>? memoField, TKey key, Func<PrincipalPermissions, TKey, bool> decide)
        where TKey : class
    {
        // Read before the graph, so that an answer decided while the graph changes is kept for the older version only.
        var graphVersion = _authorizationService.GraphVersion;
        var memo = Volatile.Read(ref memoField);
        while (memo is null || memo.GraphVersion < graphVersion)
        {
            var newer = new DecisionMemo<TKey>(graphVersion);
            var current = Interlocked.CompareExchange(ref memoField, newer, memo);
            if (ReferenceEquals(current, memo))
            {
                memo = newer;
                _principal.DropStaleMemosOfSnapshot(graphVersion);
            }
            else
            {
                memo = current;
            }
        }

        if (memo.GraphVersion != graphVersion)
        {
            return decide(this, key);
        }

        if (memo.Answers.TryGetValue(key, out var answer))
        {
            return answer;
        }

        answer = decide(this, key);
        memo.Answers.TryAdd(key, answer);
        return answer;
    }

    /// <summary>
    /// Replaces the memos older than <paramref name="graphVersion"/> with empty ones of that version, so that they no
    /// longer hold the registrations of an older graph.
    /// </summary>
    internal void DropStaleMemos(long graphVersion)
    {
        DropIfStale(ref _visibleMemo, graphVersion);
        DropIfStale(ref _readMemo, graphVersion);
    }

    /// <summary>Gets whether the memo of the current graph version, or of an older one not dropped yet, holds the subject.</summary>
    internal bool RemembersVisibility(RegisteredSubject subject) => Volatile.Read(ref _visibleMemo)?.Answers.ContainsKey(subject) == true;

    private static void DropIfStale<TKey>(ref DecisionMemo<TKey>? memoField, long graphVersion)
        where TKey : class
    {
        var memo = Volatile.Read(ref memoField);
        if (memo is not null && memo.GraphVersion < graphVersion)
        {
            // Losing to a reader that installed a newer memo keeps that one.
            Interlocked.CompareExchange(ref memoField, new DecisionMemo<TKey>(graphVersion), memo);
        }
    }

    /// <summary>
    /// Whether the method of the member may run: <c>administer</c> when it requires administration, else <c>execute</c>,
    /// within the scope of <see cref="IRoleScopedSubject"/>, and the subject is visible, see <see cref="IsVisible"/>.
    /// </summary>
    public bool CanInvoke(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) &&
        IsSharedWithPrincipal(member) &&
        (RequiresAdministration(member) ? CanAdminister(member) : _policy.IsAllowed(member, AuthorizationActions.Execute));

    /// <summary>
    /// Whether the page whose content is the member may be edited: the policy allows <c>edit</c> on it, within the scope of
    /// <see cref="IRoleScopedSubject"/>, and the subject is visible, see <see cref="IsVisible"/>.
    /// </summary>
    public bool CanEdit(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) &&
        IsSharedWithPrincipal(member) &&
        _policy.IsAllowed(member, AuthorizationActions.Edit);

    /// <summary>
    /// Whether the member may be administered: the policy allows <c>administer</c> on it, and either the member is part of
    /// user management, where a scoped grant counts, or the principal is a full administrator, see
    /// <see cref="IsFullAdministrator"/>.
    /// </summary>
    public bool CanAdminister(RegisteredSubjectProperty member)
    {
        if (!_policy.IsAllowed(member, AuthorizationActions.Administer))
        {
            return false;
        }

        return IsFullAdministrator || IsUserManagementMember(member);
    }

    // The system rules hide users from people; the person-facing decisions show them to those who may administer them,
    // so the policy, which agents and MCP clients share, stays unchanged.
    private bool IsAdministeredUserMember(RegisteredSubjectProperty member) =>
        _isPerson && member.Subject is User && CanAdminister(member);

    private bool IsVisibleAdministeredUser(RegisteredSubject subject)
    {
        if (!_isPerson || subject.Subject is not User)
        {
            return false;
        }

        var parents = subject.Parents;

        // A registration that is no longer the subject's own is stale, as after the user left the graph; its parents are
        // read first, as the policy reads them, so that the check sees them removed by then.
        if (!ReferenceEquals(subject.Subject.TryGetRegisteredSubject(), subject) || !CanAdministerAnyMember(subject))
        {
            return false;
        }

        foreach (var parent in parents)
        {
            if (_policy.CanRead(parent.Property) && _policy.IsVisible(parent.Property.Parent))
            {
                return true;
            }
        }

        return false;
    }

    private bool CanAdministerAnyMember(RegisteredSubject subject)
    {
        foreach (var member in subject.Properties)
        {
            if (CanAdminister(member))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsSharedWithPrincipal(RegisteredSubjectProperty member) => IsSharedWithPrincipal(member.Subject, member.Name);

    private bool IsSharedWithPrincipal(IInterceptorSubject subject, string memberName) =>
        subject is not IRoleScopedSubject scoped || !scoped.IsRoleScoped(memberName) || GetActThrough(scoped.ScopeRoles).IsAllowed;

    private static bool IsUserManagementMember(RegisteredSubjectProperty member) =>
        member.Subject is User ||
        (member.Subject is Authorization && member.Name is nameof(Authorization.Users) or AddUserMemberName);

    // Only a property of the type that methods are registered with is read, so that the getter of another property,
    // which may be expensive or throw, is never called.
    private static bool RequiresAdministration(RegisteredSubjectProperty member) =>
        member.Type == typeof(MethodMetadata) && member.GetValue() is MethodMetadata { RequiresAdministration: true };

    private sealed class DecisionMemo<TKey>(long graphVersion)
        where TKey : class
    {
        // Only adding locks: few callers add at once, and the lock array that the default constructor grows with the
        // table makes filling a memo much slower.
        private const int ConcurrencyLevel = 2;

        // The default of ConcurrentDictionary; a memo grows as it fills.
        private const int InitialCapacity = 31;

        public long GraphVersion { get; } = graphVersion;

        public ConcurrentDictionary<TKey, bool> Answers { get; } = new(ConcurrencyLevel, InitialCapacity, ReferenceEqualityComparer.Instance);
    }
}
