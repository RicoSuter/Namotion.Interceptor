namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>A rule with its actions as a bitmask and its selectors parsed; a null selector matches anything.</summary>
internal sealed class CompiledRule
{
    private static readonly TypeNameCache TypeNames = new();

    /// <summary>Gets the role the rule belongs to, or null for a system deny rule.</summary>
    public required AuthorizationRole? Role { get; init; }

    public required PermissionRule Rule { get; init; }

    public required ulong Actions { get; init; }

    public PathPattern[]? Paths { get; init; }

    public string[]? Types { private get; init; }

    public bool MatchesType(IInterceptorSubject subject)
        => Types is null || TypeNames.IsAssignableToAny(subject.GetType(), Types);

    public string[]? Members { get; init; }

    public string[]? Tags { get; init; }
}
