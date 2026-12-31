using System.Security.Claims;
using HomeBlaze.Authentication.Components.Sessions;
using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Sessions;

public class UserIdentityTests
{
    [Fact]
    public async Task WhenTheSessionOfAPrincipalIsChecked_ThenItIsAllowedOnlyWithTheCurrentSecurityStamp()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        await using var scope = host.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await userManager.FindByNameAsync(AdminSeeding.AdminUserName))!;
        var current = CreatePrincipal(admin.Id, await userManager.GetSecurityStampAsync(admin));
        var stale = CreatePrincipal(admin.Id, "old-stamp");

        // Act & Assert
        Assert.True(UserIdentity.IsSessionAllowed(current, host.UserStore));
        Assert.False(UserIdentity.IsSessionAllowed(stale, host.UserStore));
        Assert.False(UserIdentity.IsSessionAllowed(new ClaimsPrincipal(new ClaimsIdentity()), host.UserStore));
    }

    private static ClaimsPrincipal CreatePrincipal(string userId, string securityStamp) =>
        new(new ClaimsIdentity([new Claim(HomeBlazeClaimTypes.UserId, userId), new Claim(HomeBlazeClaimTypes.SecurityStamp, securityStamp)], "test"));
}
