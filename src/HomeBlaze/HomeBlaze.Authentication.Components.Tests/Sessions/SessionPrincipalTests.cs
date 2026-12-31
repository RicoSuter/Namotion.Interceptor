using System.Security.Claims;
using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests.Sessions;

public class SessionPrincipalTests
{
    [Fact]
    public async Task WhenAPersonWithRolesSignsIn_ThenThePrincipalHasNoRoleClaimsButItsStamp()
    {
        // Arrange
        await using var host = await AuthenticationTestHost.StartAsync();
        await using var scope = host.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();
        var admin = (await userManager.FindByNameAsync(AdminSeeding.AdminUserName))!;
        Assert.True((await userManager.AddToRoleAsync(admin, HomeBlaze.Authorization.BuiltInRoles.ReaderName)).Succeeded);

        // Act
        var principal = await factory.CreateAsync(admin);

        // Assert
        Assert.Contains(HomeBlaze.Authorization.BuiltInRoles.ReaderName, await userManager.GetRolesAsync(admin));
        Assert.Empty(principal.FindAll(ClaimTypes.Role));
        Assert.DoesNotContain(principal.Claims, claim => claim.Type.Contains("administrator", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(admin.Id, principal.FindFirst(HomeBlazeClaimTypes.UserId)?.Value);
        Assert.Equal(await userManager.GetSecurityStampAsync(admin), principal.FindFirst(HomeBlazeClaimTypes.SecurityStamp)?.Value);
    }
}
