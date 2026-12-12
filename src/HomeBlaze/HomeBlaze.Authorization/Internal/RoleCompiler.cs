using System.Collections.Immutable;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Compiles the policies of principals from one set of roles. The rules of every role are compiled once per
/// <see cref="PrincipalKind"/>, on the first use of that kind, since each kind has its own system rules, and shared by
/// all principals of the kind; an error that every principal depends on becomes the error of each result.
/// </summary>
internal sealed class RoleCompiler
{
    private static readonly HomeBlazeMemberTagProvider TagProvider = new();

    private readonly Lazy<AuthorizationDefinition>[] _definitions;

    /// <summary>
    /// The root of a compile that only checks the roles for errors and discards the policy. Compiling resolves no path,
    /// so the errors do not depend on the root, and the check works while the root of the graph is not loaded.
    /// </summary>
    public static IInterceptorSubject ValidationRoot { get; } = new Role();

    public RoleCompiler(ImmutableArray<AuthorizationRole> roles, PathProviderBase pathProvider, IInterceptorSubject root)
    {
        var kinds = Enum.GetValues<PrincipalKind>();
        _definitions = new Lazy<AuthorizationDefinition>[kinds.Length];
        foreach (var kind in kinds)
        {
            _definitions[(int)kind] = new Lazy<AuthorizationDefinition>(() =>
                AuthorizationDefinition.Create(roles, SystemRules.For(kind), AuthorizationActions.All, pathProvider, root, TagProvider,
                    knownTags: MemberTags.All));
        }
    }

    /// <summary>Compiles the policy of a principal of <paramref name="kind"/> holding <paramref name="roleNames"/>, or denies everything with the reason.</summary>
    public AuthorizationResult Compile(string[] roleNames, PrincipalKind kind)
    {
        try
        {
            return new AuthorizationResult(_definitions[(int)kind].Value.Compile(roleNames), null);
        }
        catch (AuthorizationException exception)
        {
            return new AuthorizationResult(AuthorizationPolicy.DenyAll, exception.Message);
        }
    }
}
