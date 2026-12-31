using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Authorization;

namespace HomeBlaze.Authentication.Components.Permissions;

/// <summary>
/// Requires a signed-in person, or, for a visitor who is not signed in, that the built-in user
/// <see cref="BuiltInUsers.AnonymousName"/> holds roles that compile into a policy. The fallback policy of every
/// endpoint that allows no anonymous access.
/// </summary>
internal sealed class HomeBlazeAccessRequirement : IAuthorizationRequirement
{
    /// <summary>The name of the policy made of this requirement.</summary>
    public const string PolicyName = "HomeBlazeAccess";
}
