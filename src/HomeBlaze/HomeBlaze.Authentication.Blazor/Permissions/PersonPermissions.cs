using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using AuthorizationService = HomeBlaze.Authorization.AuthorizationService;

namespace HomeBlaze.Authentication.Blazor.Permissions;

/// <summary>The permissions of a person or visitor from the inputs of their policy.</summary>
internal static class PersonPermissions
{
    /// <summary>Denies everything while the person must change their password; otherwise the permissions of their roles and kind.</summary>
    public static IUserPermissions Create(
        AuthorizationService authorizationService,
        (IReadOnlyCollection<string> Roles, PrincipalKind Kind, bool MustChangePassword) inputs) =>
        inputs.MustChangePassword
            ? FixedPermissions.DenyAll
            : PrincipalPermissions.Create(authorizationService, inputs.Roles, inputs.Kind);
}
