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
/// them: reads, writes, metadata writes, invocations, page edits and visibility follow the policy, and a member of a
/// subject that is not visible is neither read, written, run nor edited; it holds no role.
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

    public bool CanRead(RegisteredSubjectProperty member) => policy.CanRead(member) && IsVisible(member.Parent);

    public bool CanWrite(RegisteredSubjectProperty member) => policy.CanWrite(member) && IsVisible(member.Parent);

    public bool CanWriteMetadata(RegisteredSubject subject, string? propertyName) => policy.CanWriteMetadata(subject, propertyName) && IsVisible(subject);

    public bool CanInvoke(RegisteredSubjectProperty member) =>
        IsVisible(member.Parent) &&
        policy.IsAllowed(member, member.TryGetMethodMetadata() is { RequiresAdministration: true } ? AuthorizationActions.Administer : AuthorizationActions.Execute);

    public bool CanEdit(RegisteredSubjectProperty member) => policy.IsAllowed(member, AuthorizationActions.Edit) && IsVisible(member.Parent);

    public bool CanAdminister(RegisteredSubjectProperty member) => policy.IsAllowed(member, AuthorizationActions.Administer);

    public bool CanReadHistory(RegisteredSubjectProperty member) => CanRead(member) && policy.IsAllowed(member, AuthorizationActions.History);

    public bool IsVisible(RegisteredSubject subject) => policy.IsVisible(subject);

    public ActThroughResult GetActThrough(IReadOnlyCollection<string> roles) => ActThroughResult.Refuse(roles);
}
