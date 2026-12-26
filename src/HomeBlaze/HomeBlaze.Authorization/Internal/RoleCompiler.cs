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
    // Not valid role names, so that no custom role can take them, and each only in its own definition, so that no role
    // list of a principal reaches them.
    internal const string AllowAllRoleName = "(administrator)";
    internal const string UnattendedReaderRoleName = "(unattended reader)";

    private static readonly HomeBlazeMemberTagProvider TagProvider = new();

    private static readonly AuthorizationRole AllowAllRole = CreateAllowAllRole(AllowAllRoleName, AuthorizationActions.All);

    private static readonly AuthorizationRole UnattendedReaderRole =
        CreateAllowAllRole(UnattendedReaderRoleName, [PermissionAction.Read, AuthorizationActions.History]);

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
                AuthorizationDefinition.Create(roles, SystemDenyRules.For(kind), AuthorizationActions.All, pathProvider, root, TagProvider));
        }

        _administratorDefinition = new Lazy<AuthorizationDefinition>(() =>
            AuthorizationDefinition.Create(roles.Add(AllowAllRole), SystemDenyRules.ForAdministrator(), AuthorizationActions.All, pathProvider, root, TagProvider));

        // Its role alone, so that the policy depends on no role that can change or be named.
        _unattendedReaderDefinition = new Lazy<AuthorizationDefinition>(() =>
            AuthorizationDefinition.Create([UnattendedReaderRole], SystemDenyRules.For(PrincipalKind.NonHuman), AuthorizationActions.All, pathProvider, root, TagProvider));
    }

    /// <summary>Compiles the policy of a principal of <paramref name="kind"/> holding <paramref name="roleNames"/>, or denies everything with the reason.</summary>
    public AuthorizationResult Compile(string[] roleNames, PrincipalKind kind) => Compile(_definitions[(int)kind], roleNames);

    /// <summary>
    /// Compiles the policy of a signed-in person with the administrator setting holding <paramref name="roleNames"/>: every
    /// action on every member, opt-in members included, narrowed by the deny rules of their roles and
    /// <see cref="SystemDenyRules.ForAdministrator"/>; or denies everything with the reason, as for any other principal.
    /// </summary>
    public AuthorizationResult CompileAdministrator(string[] roleNames) => Compile(_administratorDefinition, [.. roleNames, AllowAllRoleName]);

    /// <summary>
    /// Compiles the policy of the unattended reader: read and history on every member, opt-in members included, narrowed
    /// by the system rules of <see cref="PrincipalKind.NonHuman"/>, whatever any role allows; never a write or a call.
    /// </summary>
    public AuthorizationResult CompileUnattendedReader() => Compile(_unattendedReaderDefinition, [UnattendedReaderRoleName]);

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

    // Allows the actions without a selector, and once per opt-in tag, which only a rule naming it covers.
    private static AuthorizationRole CreateAllowAllRole(string name, ImmutableArray<PermissionAction> actions)
    {
        var allow = ImmutableArray.CreateBuilder<PermissionRule>(1 + TagProvider.OptInTags.Length);
        allow.Add(new PermissionRule { Actions = actions });
        foreach (var tag in TagProvider.OptInTags)
        {
            allow.Add(new PermissionRule { Tags = [tag], Actions = actions });
        }

        return new AuthorizationRole { Name = name, Allow = allow.MoveToImmutable() };
    }
}
