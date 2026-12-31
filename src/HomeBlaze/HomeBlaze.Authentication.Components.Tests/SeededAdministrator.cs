using HomeBlaze.Authentication.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HomeBlaze.Authentication.Components.Tests;

/// <summary>Changes the seeded <c>admin</c> of a test host or graph.</summary>
internal static class SeededAdministrator
{
    /// <summary>
    /// Stores whether the seeded <c>admin</c> chose a password, without which they may do nothing, without changing their
    /// security stamp, and reloads them into <paramref name="userStore"/>.
    /// </summary>
    public static async Task SetClaimedAsync(IServiceProvider services, UserStore userStore, bool isClaimed)
    {
        string userId;
        await using (var scope = services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = (await userManager.FindByNameAsync(AdminSeeding.AdminUserName))!;
            user.AllowsEmptyPassword = !isClaimed;
            Assert.True((await userManager.UpdateAsync(user)).Succeeded);
            userId = user.Id;
        }

        await userStore.RefreshUserAsync(userId, CancellationToken.None);
    }
}
