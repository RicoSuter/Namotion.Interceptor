using System.Collections.Immutable;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization.Internal;

/// <summary>
/// Compiles the policies of principals from one set of roles. The rules of every role are compiled once per
/// <see cref="PrincipalKind"/>, and once for administrators, on the first use, since each has its own system rules, and
/// shared by all principals of it; an error that every principal depends on becomes the error of each result. The
/// unattended reader, see <see cref="CompileUnattendedReader"/>, has a definition of its own.
/// </summary>
internal sealed class RoleCompiler
{
    // Not a valid role name, so that no custom role can take it, and only in the definitions of administrators and of the
    // unattended reader, so that no role list of another principal reaches it.
    internal const string AllowAllRoleName = "(administrator)";

    private static readonly HomeBlazeMemberTagProvider TagProvider = new();

    private static readonly AuthorizationRole AllowAllRole = CreateAllowAllRole();

    private readonly Lazy<AuthorizationDefinition>[] _definitions;
    private readonly Lazy<AuthorizationDefinition> _administratorDefinition;
    private readonly Lazy<AuthorizationDefinition> _unattendedReaderDefinition;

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
                AuthorizationDefinition.Create(roles, SystemRules.For(kind), AuthorizationActions.All, pathProvider, root, TagProvider));
        }

        _administratorDefinition = new Lazy<AuthorizationDefinition>(() =>
            AuthorizationDefinition.Create(roles.Add(AllowAllRole), SystemRules.ForAdministrator(), AuthorizationActions.All, pathProvider, root, TagProvider));

        // The allow-all role alone, so that the policy depends on no role that can change or be named.
        _unattendedReaderDefinition = new Lazy<AuthorizationDefinition>(() =>
            AuthorizationDefinition.Create([AllowAllRole], SystemRules.For(PrincipalKind.NonHuman), AuthorizationActions.All, pathProvider, root, TagProvider));
    }

    /// <summary>Compiles the policy of a principal of <paramref name="kind"/> holding <paramref name="roleNames"/>, or denies everything with the reason.</summary>
    public AuthorizationResult Compile(string[] roleNames, PrincipalKind kind) => Compile(_definitions[(int)kind], roleNames);

    /// <summary>
    /// Compiles the policy of a signed-in person with the administrator setting holding <paramref name="roleNames"/>: every
    /// action on every member, opt-in members included, narrowed by the deny rules of their roles and
    /// <see cref="SystemRules.ForAdministrator"/>; or denies everything with the reason, as for any other principal.
    /// </summary>
    public AuthorizationResult CompileAdministrator(string[] roleNames) => Compile(_administratorDefinition, [.. roleNames, AllowAllRoleName]);

    /// <summary>
    /// Compiles the policy of the unattended reader: every action on every member, opt-in members included, narrowed by
    /// the system rules of <see cref="PrincipalKind.NonHuman"/>, whatever any role allows.
    /// </summary>
    public AuthorizationResult CompileUnattendedReader() => Compile(_unattendedReaderDefinition, [AllowAllRoleName]);

    private static AuthorizationResult Compile(Lazy<AuthorizationDefinition> definition, string[] roleNames)
    {
        try
        {
            return new AuthorizationResult(definition.Value.Compile(roleNames), null);
        }
        catch (AuthorizationException exception)
        {
            return new AuthorizationResult(AuthorizationPolicy.DenyAll, exception.Message);
        }
    }

    // Allows every action without a selector, and once per opt-in tag, which only a rule naming it covers.
    private static AuthorizationRole CreateAllowAllRole()
    {
        var allow = ImmutableArray.CreateBuilder<PermissionRule>(1 + TagProvider.OptInTags.Length);
        allow.Add(new PermissionRule { Actions = AuthorizationActions.All });
        foreach (var tag in TagProvider.OptInTags)
        {
            allow.Add(new PermissionRule { Tags = [tag], Actions = AuthorizationActions.All });
        }

        return new AuthorizationRole { Name = AllowAllRoleName, Allow = allow.MoveToImmutable() };
    }
}
