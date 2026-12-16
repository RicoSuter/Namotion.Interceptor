using Namotion.Interceptor.Authorization;

namespace HomeBlaze.Authorization.Tests;

/// <summary>
/// Roles for tests that need a principal allowed everything that no system rule denies.
/// </summary>
internal static class TestRoles
{
    /// <summary>The name of <see cref="AllowAll"/>.</summary>
    public const string AllowAllName = "allow-all";

    /// <summary>
    /// Allows every action on every member: one rule without selectors, plus one rule per opt-in tag, which a rule
    /// without tags does not cover.
    /// </summary>
    public static AuthorizationRole AllowAll() => new()
    {
        Name = AllowAllName,
        Allow =
        [
            new PermissionRule { Actions = AuthorizationActions.All },
            .. MemberTags.OptIn.Select(tag => new PermissionRule { Tags = [tag], Actions = AuthorizationActions.All })
        ]
    };
}
