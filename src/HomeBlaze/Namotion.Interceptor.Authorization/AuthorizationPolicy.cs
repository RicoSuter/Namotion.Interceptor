using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Namotion.Interceptor.Authorization.Internal;
using Namotion.Interceptor.Authorization.Internal.Compilation;
using Namotion.Interceptor.Authorization.Internal.Paths;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Paths;

namespace Namotion.Interceptor.Authorization;

/// <summary>
/// The compiled permissions of one principal, built by <see cref="AuthorizationDefinition.Compile"/>. An action on a
/// member is allowed when any allow rule of the principal's roles matches it and no deny rule of the roles or of the
/// system rules does. Immutable and safe to share across threads.
/// </summary>
public sealed class AuthorizationPolicy
{
    private static readonly ReadDecision NotReadable = new(isReachable: false, hasReadableMember: false, deniedProperty: null);

    private readonly CompiledRule[] _allow;
    private readonly CompiledRule[] _deny;
    private readonly FrozenDictionary<string, ulong> _actionBits;
    private readonly IMemberTagProvider _tagProvider;
    private readonly OptInTags? _optInTags;
    private readonly PathProviderBase _pathProvider;
    private readonly IInterceptorSubject? _root;

    internal AuthorizationPolicy(
        CompiledRule[] allow,
        CompiledRule[] deny,
        FrozenDictionary<string, ulong> actionBits,
        IMemberTagProvider tagProvider,
        OptInTags? optInTags,
        PathProviderBase pathProvider,
        IInterceptorSubject? root)
    {
        _allow = allow;
        _deny = deny;
        _actionBits = actionBits;
        _tagProvider = tagProvider;
        _optInTags = optInTags;
        _pathProvider = pathProvider;
        _root = root;
    }

    /// <summary>A policy that denies every action; the policy of a principal whose roles failed to compile.</summary>
    public static AuthorizationPolicy DenyAll { get; } = PolicyCompiler.CreateDenyAll();

    /// <summary>Whether the action is allowed on the member.</summary>
    /// <exception cref="ArgumentException">The action is not a known action of this policy; <see cref="DenyAll"/> answers no to any action instead.</exception>
    public bool IsAllowed(RegisteredSubjectProperty member, PermissionAction action)
    {
        ArgumentNullException.ThrowIfNull(member);
        return IsAllowed(member, GetBit(action));
    }

    /// <summary>
    /// Whether the action would be allowed on a member that is not in the registry, decided as
    /// <see cref="IsAllowed(RegisteredSubjectProperty, PermissionAction)"/> decides about a registered member, also when
    /// the paths of its subject cannot all be listed. Adds nothing to the registry, and asks neither the tag nor the path
    /// provider about the member.
    /// </summary>
    /// <exception cref="ArgumentException">The description is its default value, or the action is not a known action of this policy; <see cref="DenyAll"/> answers no to any action instead.</exception>
    public bool IsAllowed(in MemberDescription member, PermissionAction action)
    {
        if (member.Parent is null)
        {
            throw new ArgumentException("The description is the default value of its type and describes no member.", nameof(member));
        }

        var bit = GetBit(action);
        var context = new MatchContext();
        context.SetMember(member);
        return IsAllowedAlone(bit, ref context);
    }

    /// <summary>
    /// Whether some allow rule lists the action and could cover a member with <paramref name="tag"/>, ignoring deny rules,
    /// selectors other than tags and the member itself; it answers "may allow somewhere", not "is allowed". With a null
    /// tag, any allow rule that lists the action counts. Otherwise a rule counts when it names the tag, or names no tag
    /// and <paramref name="tag"/> is not an opt-in tag. Tags compare ignoring case. Allocates nothing.
    /// </summary>
    /// <remarks>
    /// An approximation for deciding what to offer, never a substitute for the per-member check. For an opt-in tag, false
    /// means no allow rule names it. For another tag, a rule that names a different tag of a member can still allow that
    /// member, so false does not mean that no member with the tag is allowed; never use a false answer to skip a check or
    /// a filter.
    /// </remarks>
    /// <exception cref="ArgumentException">The action is not a known action of this policy; <see cref="DenyAll"/> answers no to any action instead.</exception>
    public bool MayAllow(PermissionAction action, string? tag = null)
    {
        var bit = GetBit(action);
        var isCoveredWithoutTags = tag is null || _optInTags?.Contains(tag) != true;
        foreach (var rule in _allow)
        {
            if ((rule.Actions & bit) != 0 && (rule.Tags is null
                ? isCoveredWithoutTags
                : tag is null || ContainsTag(ImmutableCollectionsMarshal.AsImmutableArray(rule.Tags), tag)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the member may be read.</summary>
    /// <remarks>
    /// Answers for the member alone, so it can be true while its subject is not readable, for example when only the
    /// property that holds the subject is denied. A caller that reads, writes or invokes a member directly also asks
    /// <see cref="IsReadable(RegisteredSubject)"/> of its subject.
    /// </remarks>
    public bool CanRead(RegisteredSubjectProperty member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return IsAllowed(member, PolicyCompiler.ReadBit);
    }

    /// <summary>Whether at least one member of the subject is readable and the subject is reachable from the configured root through readable subject-holding properties.</summary>
    public bool IsReadable(RegisteredSubject subject) => Evaluate(subject, determineReachability: false).IsReadable;

    /// <summary>Whether the member may be written.</summary>
    public bool CanWrite(RegisteredSubjectProperty member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return IsAllowed(member, PolicyCompiler.WriteBit);
    }

    /// <summary>Answers <see cref="IsAllowed(RegisteredSubjectProperty, PermissionAction)"/> and names the rules that decided it. May allocate; not for hot paths.</summary>
    /// <exception cref="ArgumentException">The action is not a known action of this policy; <see cref="DenyAll"/> answers no to any action instead.</exception>
    public PermissionDecision Explain(RegisteredSubjectProperty member, PermissionAction action)
    {
        ArgumentNullException.ThrowIfNull(member);
        var bit = GetBit(action);
        var context = new MatchContext();
        context.SetMember(member);
        try
        {
            var allowed = FindMatch(_allow, bit, isDeny: false, ref context);
            var denied = FindMatch(_deny, bit, isDeny: true, ref context);
            return new PermissionDecision(allowed, denied, allowed is null ? FindUncoveredOptInTag(bit, ref context) : null);
        }
        finally
        {
            context.ReturnRentedState();
        }
    }

    /// <summary>
    /// Answers <see cref="IsReadable(RegisteredSubject)"/>, says whether the subject is reachable, also when none of its
    /// members is readable, and, when it is not reachable, names an unreadable link on the way.
    /// </summary>
    public ReadDecision ExplainReadable(RegisteredSubject subject) => Evaluate(subject, determineReachability: true);

    // Without determineReachability, a subject without a readable member is answered without the walk, and the
    // decision's reachability and denied property are not meaningful.
    private ReadDecision Evaluate(RegisteredSubject subject, bool determineReachability)
    {
        ArgumentNullException.ThrowIfNull(subject);

        // The version validates only reads of the registry in the subject's context, and only from an instance it holds.
        // Without that registry, and in an attempt where it does not hold the instance (detached, being attached, or
        // registered by another graph's registry), no walk could be validated, so the subject is not readable.
        if (!AuthorizationGraph.TryCreate(subject, _root, out var graph))
        {
            return NotReadable;
        }

        var state = EvaluationState.Rent();
        try
        {
            // The member checks, the walk and its link checks run in one attempt, so the answer rests on one instant.
            var read = graph.BeginRead();
            while (read.TryBegin())
            {
                state.Clear();
                var decision = graph.IsCurrent(subject) ? EvaluateOnce(subject, state, graph, determineReachability) : NotReadable;
                if (read.TryEnd())
                {
                    return decision;
                }
            }

            return NotReadable;
        }
        finally
        {
            EvaluationState.Return(state);
        }
    }

    private ReadDecision EvaluateOnce(RegisteredSubject subject, EvaluationState state, AuthorizationGraph graph, bool determineReachability)
    {
        var hasReadableMember = HasReadableMember(subject, state, graph, out var subjectPaths);
        if (!hasReadableMember && !determineReachability)
        {
            return NotReadable;
        }

        RegisteredSubjectProperty? deniedProperty = null;
        var isReachable = IsReachable(subject, state, graph, subjectPaths, ref deniedProperty);
        return new ReadDecision(isReachable, hasReadableMember, isReachable ? null : deniedProperty);
    }

    private ulong GetBit(PermissionAction action)
    {
        if (_actionBits.TryGetValue(action.Name, out var bit))
        {
            return bit;
        }

        if (_actionBits.Count == 0)
        {
            // DenyAll knows no actions and answers no to all of them.
            return 0;
        }

        throw new ArgumentException($"Action '{action}' is not a known action of this policy.", nameof(action));
    }

    private bool IsAllowed(RegisteredSubjectProperty member, ulong bit)
    {
        var context = new MatchContext();
        context.SetMember(member);
        return IsAllowedAlone(bit, ref context);
    }

    private bool IsAllowed(ulong bit, ref MatchContext context)
        => FindMatch(_allow, bit, isDeny: false, ref context) is not null && FindMatch(_deny, bit, isDeny: true, ref context) is null;

    // Answers a question that is not part of a subject evaluation.
    private bool IsAllowedAlone(ulong bit, ref MatchContext context)
    {
        try
        {
            return IsAllowed(bit, ref context);
        }
        finally
        {
            context.ReturnRentedState();
        }
    }

    private CompiledRule? FindMatch(CompiledRule[] rules, ulong bit, bool isDeny, ref MatchContext context)
    {
        foreach (var rule in rules)
        {
            if (Matches(rule, bit, isDeny, ref context))
            {
                return rule;
            }
        }

        return null;
    }

    // Called when no allow rule matched, so every allow rule whose selectors match lacks an opt-in tag of the member,
    // and without opt-in tags none does.
    private string? FindUncoveredOptInTag(ulong bit, ref MatchContext context)
    {
        if (_optInTags is null)
        {
            return null;
        }

        foreach (var rule in _allow)
        {
            if ((rule.Actions & bit) != 0 && MatchesSelectors(rule, isDeny: false, ref context))
            {
                var uncovered = GetUncoveredOptInTags(rule, ref context);
                return uncovered == 0 ? null : _optInTags.GetName(uncovered);
            }
        }

        return null;
    }

    // Cheapest first; the paths are enumerated once per evaluation and only when a location-dependent pattern needs them,
    // so an allow rule that does not cover the member's opt-in tags never enumerates them.
    private bool Matches(CompiledRule rule, ulong bit, bool isDeny, ref MatchContext context)
    {
        if ((rule.Actions & bit) == 0 || !MatchesSelectorsWithoutPaths(rule, ref context, out var matchesPaths))
        {
            return false;
        }

        if (!isDeny && GetUncoveredOptInTags(rule, ref context) != 0)
        {
            return false;
        }

        return matchesPaths || MatchesPaths(rule, isDeny, ref context);
    }

    // The opt-in tags of the member that the allow rule, whose selectors matched, does not name; the rule covers the
    // member only when there are none. Callers must have matched the rule's selectors; the shortcut below relies on
    // that and on CompiledRule.Tags being distinct ignoring case.
    private ulong GetUncoveredOptInTags(CompiledRule rule, ref MatchContext context)
    {
        // The rule's distinct tags all matched, so a member with no more tags than the rule names has only tags the rule
        // names, its opt-in tags included, and needs no lookup.
        if (_optInTags is null || (rule.Tags is not null && context.Tags.Length <= rule.Tags.Length))
        {
            return 0;
        }

        if (!context.HasOptInTagBits)
        {
            context.OptInTagBits = _optInTags.GetBits(GetTags(ref context).AsSpan());
            context.HasOptInTagBits = true;
        }

        return context.OptInTagBits & ~rule.NamedOptInTags;
    }

    private bool MatchesSelectors(CompiledRule rule, bool isDeny, ref MatchContext context)
        => MatchesSelectorsWithoutPaths(rule, ref context, out var matchesPaths) && (matchesPaths || MatchesPaths(rule, isDeny, ref context));

    // Every selector but the location-dependent path patterns; matchesPaths says whether the path selector matched
    // without the subject's paths.
    private bool MatchesSelectorsWithoutPaths(CompiledRule rule, ref MatchContext context, out bool matchesPaths)
    {
        matchesPaths = rule.Paths is null;
        if (rule.SegmentGlobs is not null)
        {
            if (Glob.IsMatchAny(rule.SegmentGlobs, GetMemberSegment(ref context)))
            {
                matchesPaths = true;
            }
            else if (rule.Paths is null)
            {
                return false;
            }
        }

        if (rule.Tags is not null && !HasAllTags(GetTags(ref context), rule.Tags))
        {
            return false;
        }

        return rule.MatchesType(context.Parent.Subject);
    }

    // A deny rule fails closed: when some path of the subject could not be written, it may be the one the rule names,
    // and it matches the structural spellings of each link whether or not a property shadows them. A pattern whose last
    // segment does not match the member's segment matches through no path, so it neither enumerates nor fails closed.
    private bool MatchesPaths(CompiledRule rule, bool isDeny, ref MatchContext context)
    {
        if (rule.MemberGlobs is not null && !Glob.IsMatchAny(rule.MemberGlobs, GetMemberSegment(ref context)))
        {
            return false;
        }

        if (!context.HasPaths)
        {
            context.Paths = GetPaths(ref context);
            context.HasPaths = true;
        }

        if (isDeny && !context.Paths.IsComplete)
        {
            return true;
        }

        return context.Paths.AnyMatches(rule.Paths!, GetMemberSegment(ref context), isDeny);
    }

    private string GetMemberSegment(ref MatchContext context)
        => context.MemberSegment ??= SubjectPaths.GetSegment(_pathProvider, context.Member!);

    private ImmutableArray<string> GetTags(ref MatchContext context)
    {
        if (context.Tags.IsDefault)
        {
            var tags = _tagProvider.GetTags(context.Member!);
            if (tags.IsDefault)
            {
                throw new InvalidOperationException(
                    $"{_tagProvider.GetType().FullName}.GetTags returned a default array; return an empty array for a member without tags.");
            }

            context.Tags = tags;
        }

        return context.Tags;
    }

    private static bool HasAllTags(ImmutableArray<string> memberTags, string[] requiredTags)
    {
        foreach (var required in requiredTags)
        {
            if (!ContainsTag(memberTags, required))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ContainsTag(ImmutableArray<string> memberTags, string tag)
    {
        foreach (var memberTag in memberTags)
        {
            if (string.Equals(memberTag, tag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    // Every path of the subject as of one instant of the graph; a root has the single empty path. When the registry
    // changed during every attempt, no path is listed, so an allow cannot match a path that never existed. In a subject
    // evaluation the evaluation validates its attempt as a whole, and each subject's paths are built once per attempt.
    private PathList GetPaths(ref MatchContext context)
    {
        var subject = context.Parent;
        if (context.SharedState is { } sharedState)
        {
            return sharedState.GetPaths(subject, _pathProvider, Limits.MaxPaths, context.Graph, out context.ReleasablePathsStart);
        }

        // Only the registry in the subject's context validates reads of its paths, and only from an instance it holds.
        // Otherwise the paths are unknown.
        if (!AuthorizationGraph.TryCreate(subject, _root, out var graph))
        {
            return PathList.Unknown;
        }

        // The paths live in the state, so the context keeps it until the question is answered.
        var state = context.RentedState ??= EvaluationState.Rent();
        var read = graph.BeginRead();
        while (read.TryBegin())
        {
            state.Clear();
            var paths = graph.IsCurrent(subject) ? state.BuildPaths(subject, _pathProvider, Limits.MaxPaths, graph) : PathList.Unknown;
            if (read.TryEnd())
            {
                return paths;
            }
        }

        return PathList.Unknown;
    }

    // Also hands out the subject's paths when a rule needed them, for the walk to derive its owners' paths from; none otherwise.
    private bool HasReadableMember(RegisteredSubject subject, EvaluationState state, AuthorizationGraph graph, out PathList subjectPaths)
    {
        var context = new MatchContext { SharedState = state, Graph = graph };
        var hasReadableMember = false;
        foreach (var member in subject.Properties)
        {
            context.SetMember(member);
            if (IsAllowed(PolicyCompiler.ReadBit, ref context))
            {
                hasReadableMember = true;
                break;
            }
        }

        subjectPaths = context.HasPaths ? context.Paths : default;
        return hasReadableMember;
    }

    // True when some chain of readable subject-holding properties leads to the configured root. Otherwise deniedProperty
    // is the first unreadable link found in depth-first order, or stays null when every chain returns to a subject
    // already walked or ends at a subject without parents other than the configured root. The subject must be current
    // in the attempt. Iterative, so a deep graph cannot overflow the stack; a cursor with untried parents waits in
    // pending, which a single-parent chain never needs.
    private bool IsReachable(RegisteredSubject subject, EvaluationState state, AuthorizationGraph graph, PathList subjectPaths, ref RegisteredSubjectProperty? deniedProperty)
    {
        HashSet<RegisteredSubject>? visited = null;
        List<ParentCursor>? pending = null;
        var hasCursor = TryEnter(graph, subject, 0, ref visited, out var cursor, out var isRoot);
        var cursorPaths = subjectPaths;
        var context = new MatchContext { SharedState = state, Graph = graph };
        while (!isRoot)
        {
            if (!hasCursor)
            {
                if (pending is null || pending.Count == 0)
                {
                    return false;
                }

                cursor = pending[^1];
                pending.RemoveAt(pending.Count - 1);

                // A waiting cursor's subject has several parents, so its paths give no owner's paths.
                cursorPaths = default;
            }

            var parent = cursor.Parents[cursor.Next];
            if (cursor.Next + 1 < cursor.Parents.Length)
            {
                (pending ??= []).Add(cursor with { Next = cursor.Next + 1 });
            }

            if (!IsLinkReadable(ref context, parent.Property, cursor, ref cursorPaths))
            {
                deniedProperty ??= parent.Property;
                hasCursor = false;
                continue;
            }

            hasCursor = TryEnter(graph, parent.Property.Parent, cursor.Depth + 1, ref visited, out cursor, out isRoot);
        }

        return true;
    }

    // Only the configured root without parents completes the walk; another subject without parents or a cycle ends
    // this branch.
    private static bool TryEnter(
        AuthorizationGraph graph, RegisteredSubject subject, int depth, ref HashSet<RegisteredSubject>? visited, out ParentCursor cursor, out bool isRoot)
    {
        cursor = default;
        isRoot = false;
        var parents = subject.Parents;
        if (parents.Length == 0)
        {
            isRoot = graph.IsConfiguredRoot(subject.Subject);
            return false;
        }

        // Already explored from here, or a cycle: no new route to a root through this subject.
        if ((parents.Length > 1 || depth >= Limits.WalkVisitedTrackingDepth) && !(visited ??= []).Add(subject))
        {
            return false;
        }

        cursor = new ParentCursor(parents, 0, depth);
        return true;
    }

    // Checks the link to the cursor's next parent and replaces cursorPaths by the owner's single chain, if it has one.
    // The owner of a single chain's last link has that chain without the link, exactly what its own enumeration builds,
    // so a deep chain is not enumerated once per link. Any other paths could differ from the owner's, if only in
    // whether the search budget lasted, so the owner's are built and released after the check.
    private bool IsLinkReadable(ref MatchContext context, RegisteredSubjectProperty link, in ParentCursor cursor, ref PathList cursorPaths)
    {
        context.SetMember(link);
        context.HasPaths = cursor.Parents.Length == 1 && cursorPaths.IsSingleChain;
        context.Paths = context.HasPaths ? cursorPaths.WithoutLastLink() : default;
        context.ReleasablePathsStart = -1;

        var isReadable = IsAllowed(PolicyCompiler.ReadBit, ref context);
        if (!context.HasPaths)
        {
            cursorPaths = default;
        }
        else if (context.Paths.IsSingleChain)
        {
            cursorPaths = context.Paths;
        }
        else
        {
            cursorPaths = default;
            if (context.ReleasablePathsStart >= 0)
            {
                context.SharedState!.ReleasePaths(context.ReleasablePathsStart);
            }
        }

        return isReadable;
    }

    private readonly record struct ParentCursor(ImmutableArray<SubjectPropertyParent> Parents, int Next, int Depth);

    // The facts one question derives, each at most once and only when a rule needs it.
    private struct MatchContext
    {
        public RegisteredSubject Parent;

        // Null for a described member, whose tags and segment are set from the start.
        public RegisteredSubjectProperty? Member;
        public ImmutableArray<string> Tags;

        // The bits of the member's opt-in tags, valid when HasOptInTagBits is set.
        public ulong OptInTagBits;
        public bool HasOptInTagBits;
        public string? MemberSegment;
        public PathList Paths;
        public bool HasPaths;

        // Where the paths this question built start in the shared state, when no later question uses them; -1 otherwise.
        public int ReleasablePathsStart;

        // When set, the question is part of a subject evaluation, which validates the reads of all its questions at once
        // instead of each enumeration on its own.
        public EvaluationState? SharedState;
        public AuthorizationGraph Graph;

        // The state a question on its own rented for its paths, which point into it until the question is answered.
        public EvaluationState? RentedState;

        // The paths belong to the subject, not the member, so they are kept for the next member of the same subject.
        public void SetMember(RegisteredSubjectProperty member)
        {
            Parent = member.Parent;
            Member = member;
            Tags = default;
            HasOptInTagBits = false;
            MemberSegment = null;
        }

        public void SetMember(in MemberDescription member)
        {
            Parent = member.Parent!;
            Member = null;
            Tags = member.Tags;
            HasOptInTagBits = false;
            MemberSegment = member.Segment;
        }

        public void ReturnRentedState()
        {
            if (RentedState is not null)
            {
                EvaluationState.Return(RentedState);
                RentedState = null;
            }
        }
    }
}
