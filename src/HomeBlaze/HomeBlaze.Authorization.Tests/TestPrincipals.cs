namespace HomeBlaze.Authorization.Tests;

/// <summary>The permissions of the principals that tests decide for.</summary>
public static class TestPrincipals
{
    /// <summary>Gets the permissions of a signed-in person with the administrator setting and no roles, a full administrator.</summary>
    public static PrincipalPermissions Administrator(AuthorizationService service) =>
        PrincipalPermissions.Create(service, [], PrincipalKind.Person, isAdministrator: true);
}
