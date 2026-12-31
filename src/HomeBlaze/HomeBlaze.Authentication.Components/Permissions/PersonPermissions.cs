using HomeBlaze.Authentication.Components.Sessions;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using AuthorizationService = HomeBlaze.Authorization.AuthorizationService;

namespace HomeBlaze.Authentication.Components.Permissions;

/// <summary>The permissions of a person or visitor from the inputs of their policy.</summary>
internal static class PersonPermissions
{
    /// <summary>
    /// Denies everything while the person must change their password, administrator or not; otherwise the permissions of
    /// their roles, kind and administrator setting.
    /// </summary>
    public static IUserPermissions Create(AuthorizationService authorizationService, PolicyInputs inputs) =>
        inputs.MustChangePassword
            ? FixedPermissions.DenyAll
            : PrincipalPermissions.Create(authorizationService, inputs.Roles, inputs.Kind, inputs.IsAdministrator);
}
