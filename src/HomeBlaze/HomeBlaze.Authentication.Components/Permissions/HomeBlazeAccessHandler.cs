using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Authorization;
using AuthorizationService = HomeBlaze.Authorization.AuthorizationService;

namespace HomeBlaze.Authentication.Components.Permissions;

/// <summary>Decides the <see cref="HomeBlazeAccessRequirement"/>.</summary>
internal sealed class HomeBlazeAccessHandler(UserStore userStore, AuthorizationService authorizationService)
    : AuthorizationHandler<HomeBlazeAccessRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, HomeBlazeAccessRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true || IsAnonymousAllowed())
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }

    private bool IsAnonymousAllowed()
    {
        var anonymousRoles = userStore.AnonymousRoles;
        return anonymousRoles.Count > 0 && authorizationService.GetPolicy(anonymousRoles, PrincipalKind.Anonymous).Error is null;
    }
}
