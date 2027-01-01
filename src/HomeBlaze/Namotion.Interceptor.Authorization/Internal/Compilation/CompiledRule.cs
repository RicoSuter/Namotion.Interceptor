using Namotion.Interceptor.Authorization.Internal.Paths;

namespace Namotion.Interceptor.Authorization.Internal.Compilation;

/// <summary>A rule with its actions as a bitmask and its selectors parsed; a null selector matches anything.</summary>
internal sealed class CompiledRule
{
    private static readonly TypeNameCache TypeNames = new();

    /// <summary>Gets the role the rule belongs to, or null for a system deny rule.</summary>
    public required AuthorizationRole? Role { get; init; }

    public required PermissionRule Rule { get; init; }

    public required ulong Actions { get; init; }

    /// <summary>Gets the globs over the member's segment of the location-independent path patterns (see <see cref="PathPattern.SegmentGlob"/>), or null when there are none.</summary>
    public string[]? SegmentGlobs { get; init; }

    /// <summary>Gets the path patterns that depend on the member's location, or null when there are none.</summary>
    public PathPattern[]? Paths { get; init; }

    /// <summary>Gets the globs of which the member's segment must match one for a pattern of <see cref="Paths"/> to match (see <see cref="PathPattern.MemberGlob"/>), or null when one of those patterns ends in <c>**</c>.</summary>
    public string[]? MemberGlobs { get; init; }

    public string[]? Types { private get; init; }

    public bool MatchesType(IInterceptorSubject subject)
        => Types is null || TypeNames.IsAssignableToAny(subject.GetType(), Types);

    /// <summary>Gets the tags a member must all carry, distinct ignoring case, or null when there are none.</summary>
    public string[]? Tags { get; init; }

    /// <summary>Gets the bits of the opt-in tags that <see cref="Tags"/> names (see <see cref="OptInTags"/>); zero for a deny rule, which opt-in tags do not affect.</summary>
    public ulong NamedOptInTags { get; init; }
}
