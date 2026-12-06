using System.Security.Claims;

namespace HomeBlaze.Authentication;

/// <summary>The claim types of a HomeBlaze session, which the identity options are configured with.</summary>
public static class HomeBlazeClaimTypes
{
    /// <summary>The claim of the user id.</summary>
    public const string UserId = ClaimTypes.NameIdentifier;

    /// <summary>The claim of the security stamp.</summary>
    public const string SecurityStamp = "AspNet.Identity.SecurityStamp";
}
