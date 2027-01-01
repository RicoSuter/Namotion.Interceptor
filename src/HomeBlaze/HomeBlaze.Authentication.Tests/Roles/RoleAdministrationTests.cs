using HomeBlaze.Authorization;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Testing;
using Xunit;

namespace HomeBlaze.Authentication.Tests.Roles;

public class RoleAdministrationTests
{
    [Fact]
    public async Task WhenTheFlagOfAnAdministratorIsClearedWhileTheirRoleSaveWaits_ThenTheSaveIsRefused()
    {
        // Arrange
        await using var graph = await AuthenticationTestGraph.CreateAsync();
        await graph.AddAdministratorAsync("boss");
        var bossId = graph.UserStore.GetUserId("boss")!;
        var roleAdministration = new RoleAdministration(graph.RoleStore, graph.UserStore, () => bossId);
        var clearHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseClear = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        graph.HoldUserUpdatesWhile = user =>
        {
            if (user.UserName != "boss")
            {
                return Task.CompletedTask;
            }

            clearHeld.TrySetResult();
            return releaseClear.Task;
        };
        var clear = graph.AdministrationAs(graph.AdminUserId).SetAdministratorAsync("boss", false, CancellationToken.None);
        await clearHeld.Task.WaitAsync(TestTimeouts.Default);

        // Act: the save waits on the gate, which the clear holds until it is released.
        var save = roleAdministration.SaveRoleAsync(null, new AuthorizationRole { Name = "guests", Includes = [BuiltInRoles.ReaderName] }, null, CancellationToken.None);
        var saveWaited = !save.IsCompleted;
        releaseClear.SetResult();
        var cleared = await clear;
        var saved = await save;

        // Assert
        Assert.True(saveWaited);
        Assert.True(cleared.Succeeded, cleared.Error);
        Assert.False(saved.Succeeded);
        Assert.Equal(RoleStore.ActorRefusal, saved.Error);
        Assert.Null(graph.RoleStore.GetConcurrencyStamp("guests"));
    }
}
