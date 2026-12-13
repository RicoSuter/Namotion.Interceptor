using System.Collections.Concurrent;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services.Metadata;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.Authorization;

/// <summary>
/// What a principal may see and do, decided with the policy of its roles, kind and administrator setting from one
/// authorization snapshot: people, visitors, agents, the <c>/mcp</c> client and automations. Only a
/// <see cref="PrincipalKind.Person"/> is a full administrator; the system rules reserve administration for administrators
/// and refuse agents to non-human principals and visitors. Its answers never change; the answers about
/// subjects and members it remembers follow <see cref="AuthorizationService.GraphVersion"/>. Thread-safe.
/// </summary>
public sealed class PrincipalPermissions : IUserPermissions
{
    private readonly AuthorizationService _authorizationService;

    private readonly PrincipalPolicy _principal;

    private readonly AuthorizationPolicy _policy;

    // Replaced when the graph version grew, never by an older one and never set back to null; a reader of an older
    // version decides without it.
    private DecisionMemo<RegisteredSubject>? _visibleMemo;
    private DecisionMemo<RegisteredSubjectProperty>? _readMemo;

    internal PrincipalPermissions(AuthorizationService authorizationService, PrincipalPolicy principal)
    {
        _authorizationService = authorizationService;
        _principal = principal;
        _policy = principal.Policy;
    }

    /// <summary>What the snapshot knows about the principal that these permissions decide for.</summary>
    public PrincipalPolicy Principal => _principal;

    /// <summary>
    /// Gets the permissions of a principal of <paramref name="kind"/> holding <paramref name="roles"/>, with the
    /// administrator setting when <paramref name="isAdministrator"/> is true, all from the <see cref="PrincipalPolicy"/> of
    /// the current snapshot, which holds them; they deny everything when the roles do not compile, see
    /// <see cref="AuthorizationServiceRoleExtensions.GetPrincipal"/>.
    /// </summary>
    /// <remarks>
    /// Every caller with the same roles, kind and setting gets the same instance until the roles or the authorization
    /// change, so they share what it remembers.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="isAdministrator"/> is true for a kind other than <see cref="PrincipalKind.Person"/>.</exception>
    public static PrincipalPermissions Create(
        AuthorizationService authorizationService, IReadOnlyCollection<string> roles, PrincipalKind kind, bool isAdministrator)
    {
        ArgumentNullException.ThrowIfNull(authorizationService);

        return authorizationService.GetPrincipal(roles, kind, isAdministrator).GetPermissions(authorizationService);
    }

    /// <inheritdoc />
    public bool IsFullAdministrator => _principal.IsFullAdministrator;

    /// <summary>
    /// Gets the value of the member as the principal is shown it: the order in the metadata of a folder and its
    /// <c>ChildOrder</c> name only the children the principal is shown through the member of the folder that holds them.
    /// </summary>
    public object? GetValue(RegisteredSubjectProperty member) => ChildOrdering.FilterOrder(member, member.GetValue(), this);

    /// <summary>
    /// Whether the member may be read: as the policy allows, and the subject is visible, see <see cref="IsVisible"/>.
    /// </summary>
    /// <remarks>Remembered per member until <see cref="AuthorizationService.GraphVersion"/> changes.</remarks>
    public bool CanRead(RegisteredSubjectProperty member) =>
        Remember(ref _readMemo, member, static (permissions, readMember) => permissions._policy.CanRead(readMember)) &&
        IsVisible(member.Parent);

    /// <summary>
    /// Whether the member may be written: as the policy allows, whose system rules leave configuration and the members that
    /// hold subjects to administrators; and the subject is visible, see <see cref="IsVisible"/>.
    /// </summary>
    public bool CanWrite(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) &&
        _policy.CanWrite(member);

    /// <summary>
    /// Whether the metadata may be written, decided as <see cref="CanWrite"/> decides about the member that holds it, also
    /// while there is none, see <see cref="MetadataAuthorization.CanWriteMetadata"/>. False when there can be no such
    /// metadata, and when the subject is not visible, see <see cref="IsVisible"/>.
    /// </summary>
    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) =>
        IsVisible(subject) &&
        _policy.CanWriteMetadata(subject, propertyName);

    /// <summary>
    /// Whether the history of the member may be read: the member may be read, see <see cref="CanRead"/>, and the policy
    /// allows its history.
    /// </summary>
    public bool CanReadHistory(RegisteredSubjectProperty member) =>
        CanRead(member) && _policy.IsAllowed(member, AuthorizationActions.History);

    /// <summary>Whether the subject is visible, as the policy allows.</summary>
    /// <remarks>Remembered per subject until <see cref="AuthorizationService.GraphVersion"/> changes.</remarks>
    public bool IsVisible(RegisteredSubject subject) =>
        Remember(ref _visibleMemo, subject, static (permissions, visibleSubject) => permissions._policy.IsReadable(visibleSubject));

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
    /// Whether the method of the member may run: the policy allows <c>execute</c>, whose system rules leave the operations
    /// that require administration to administrators; and the subject is visible, see <see cref="IsVisible"/>.
    /// </summary>
    public bool CanInvoke(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) &&
        _policy.IsAllowed(member, AuthorizationActions.Execute);

    /// <summary>
    /// Whether the page whose content is the member may be edited: the policy allows <c>edit</c> on it, and the subject is
    /// visible, see <see cref="IsVisible"/>.
    /// </summary>
    public bool CanEdit(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) &&
        _policy.IsAllowed(member, AuthorizationActions.Edit);

    /// <summary>
    /// Whether the member may be administered: the principal is a full administrator, see
    /// <see cref="PrincipalPolicy.IsFullAdministrator"/>, and may do the action its administration needs: run it, see
    /// <see cref="CanInvoke"/>, for a method; read it, see <see cref="CanRead"/>, for a member of the authorization, a
    /// role or a user, which change only through their operations; and write it, see <see cref="CanWrite"/>, for any other.
    /// </summary>
    public bool CanAdminister(RegisteredSubjectProperty member)
    {
        if (!_principal.IsFullAdministrator)
        {
            return false;
        }

        if (member.Type == typeof(MethodMetadata))
        {
            return CanInvoke(member);
        }

        return member.Subject is Authorization or Role or User ? CanRead(member) : CanWrite(member);
    }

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
