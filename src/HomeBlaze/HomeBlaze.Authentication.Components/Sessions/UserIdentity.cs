using System.Security.Claims;
using HomeBlaze.Authorization;

namespace HomeBlaze.Authentication.Components.Sessions;

/// <summary>Who a principal is to the policy: a signed-in person, a visitor who is not signed in, or not known yet.</summary>
internal sealed class UserIdentity
{
    private UserIdentity(string? userId, bool isSignedIn, bool isKnown)
    {
        UserId = userId;
        IsSignedIn = isSignedIn;
        IsKnown = isKnown;
    }

    /// <summary>The identity while the authentication state is not known; it holds no roles.</summary>
    public static UserIdentity Unknown { get; } = new(null, isSignedIn: false, isKnown: false);

    /// <summary>A visitor who is not signed in; holds the roles of <see cref="BuiltInUsers.AnonymousName"/>.</summary>
    public static UserIdentity SignedOut { get; } = new(null, isSignedIn: false, isKnown: true);

    /// <summary>The id of the signed-in person; null when not signed in, or when the principal names no user.</summary>
    public string? UserId { get; }

    public bool IsSignedIn { get; }

    private bool IsKnown { get; }

    public PrincipalKind Kind => IsSignedIn ? PrincipalKind.Person : PrincipalKind.Anonymous;

    public static UserIdentity From(ClaimsPrincipal principal) =>
        principal.Identity?.IsAuthenticated == true
            ? new UserIdentity(principal.FindFirstValue(HomeBlazeClaimTypes.UserId), isSignedIn: true, isKnown: true)
            : SignedOut;

    /// <summary>
    /// Whether <paramref name="userStore"/> allows the session of <paramref name="principal"/>: it names a user that
    /// <see cref="UserStore.IsSessionAllowed"/> allows with the security stamp it carries.
    /// </summary>
    public static bool IsSessionAllowed(ClaimsPrincipal principal, UserStore userStore) =>
        principal.FindFirstValue(HomeBlazeClaimTypes.UserId) is { } userId &&
        userStore.IsSessionAllowed(userId, principal.FindFirstValue(HomeBlazeClaimTypes.SecurityStamp));

    /// <summary>
    /// Whether the signed-in person must change their password before they may see or do anything, as
    /// <see cref="UserStore.RequiresPasswordChange"/> says now; also true for a signed-in principal that names no user.
    /// False for a visitor and while unknown, who hold the roles of <see cref="GetRoles"/>.
    /// </summary>
    public bool RequiresPasswordChange(UserStore userStore) =>
        IsSignedIn && (UserId is null || userStore.RequiresPasswordChange(UserId));

    /// <summary>
    /// Gets the roles, the kind, whether the person is an administrator and whether they must change their password, which
    /// the policy is decided from; for a signed-in person all from the same state of <paramref name="userStore"/>. Only a
    /// signed-in person the store knows can be an administrator.
    /// </summary>
    public PolicyInputs GetPolicyInputs(UserStore userStore)
    {
        if (!IsSignedIn)
        {
            return new PolicyInputs(GetRoles(userStore), Kind, IsAdministrator: false, MustChangePassword: false);
        }

        if (UserId is null)
        {
            return new PolicyInputs([], Kind, IsAdministrator: false, MustChangePassword: true);
        }

        var (roles, isAdministrator, mustChangePassword) = userStore.GetPolicyInputs(UserId);
        return new PolicyInputs(roles, Kind, isAdministrator, mustChangePassword);
    }

    /// <summary>
    /// Gets the roles as stored now: those the person acts with (see <see cref="UserStore.GetRoles"/>), those of
    /// <see cref="BuiltInUsers.AnonymousName"/> for a visitor, and none while unknown.
    /// </summary>
    public IReadOnlyCollection<string> GetRoles(UserStore userStore)
    {
        if (IsSignedIn)
        {
            return UserId is null ? [] : userStore.GetRoles(UserId);
        }

        return IsKnown ? userStore.AnonymousRoles : [];
    }
}
