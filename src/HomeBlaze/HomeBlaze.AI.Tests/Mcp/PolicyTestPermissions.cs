using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Tests.Mcp;

/// <summary>
/// The permissions of a person in the browser under a compiled policy, as far as the methods that write metadata ask
/// them: reads, writes, metadata writes, invocations and visibility follow the policy; it holds no role.
/// </summary>
internal sealed class PolicyTestPermissions(AuthorizationPolicy policy) : IUserPermissions
{
    /// <summary>
    /// Compiles the policy of a person with the built-in roles and <paramref name="customRoles"/> for
    /// <paramref name="roleName"/> over the graph of <paramref name="root"/>, with the system rules of people.
    /// </summary>
    public static PolicyTestPermissions ForPerson(string roleName, IInterceptorSubject root, params AuthorizationRole[] customRoles)
    {
        using var service = new AuthorizationService(root.Context, () => root);
        return new(AuthorizationDefinition.Create(
            [.. BuiltInRoles.All, .. customRoles],
            SystemRules.For(PrincipalKind.Person),
            AuthorizationActions.All,
            service.PathProvider,
            root,
            new HomeBlazeMemberTagProvider()).Compile([roleName]));
    }

    public event Action? Changed
    {
        add
        {
            // The answers never change.
        }

        remove
        {
            // Nothing was subscribed.
        }
    }

    public bool CanRead(RegisteredSubjectProperty member) => policy.CanRead(member);

    public bool CanWrite(RegisteredSubjectProperty member) => policy.CanWrite(member);

    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => policy.CanWriteMetadata(subject, propertyName);

    public bool CanInvoke(RegisteredSubjectProperty member) =>
        policy.IsAllowed(member, member.TryGetMethodMetadata() is { RequiresAdministration: true } ? AuthorizationActions.Administer : AuthorizationActions.Execute);

    public bool CanAdminister(RegisteredSubjectProperty member) => policy.IsAllowed(member, AuthorizationActions.Administer);

    public bool CanReadHistory(RegisteredSubjectProperty member) => CanRead(member) && policy.IsAllowed(member, AuthorizationActions.History);

    public bool CanShow(RegisteredSubject subject) => policy.IsVisible(subject);

    public bool HoldsAllRoles(IReadOnlyCollection<string> roles) => false;

    public bool CanActThrough(IReadOnlyCollection<string> roles) => false;

    public IReadOnlyList<string> GetRolesWithDenyRulesMissingFrom(IReadOnlyCollection<string> roles) => [];
}
