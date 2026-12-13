using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Tests.Testing;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests;

/// <summary>
/// What the conditions and action arguments of a running automation read: every value its paths name, whatever its
/// roles, except what the system rules of non-human principals deny, such as secrets and the private details of users.
/// </summary>
public class ConditionReadTests
{
    private const string EmailPath = "/Authorization/Users[alice]/Email";

    [Fact]
    public async Task WhenAConditionReadsAUsersEmailOrASecret_ThenItReadsNothing()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation => automation.Rules = Keyed(
            ("email", On("Email", When(EmailPath + " == 'alice@example.com'"), Invoke("/Blinds/Close"))),
            ("secret", On("Secret", When("/Weather/ApiKey == 'secret'"), Set("/Blinds/Tilt", "0.5"))),
            ("gust", On("Gust", When("/Weather/Gust > 8"), Set("/Blinds/Position", "5")))));
        await AddUserAsync(host);

        // Act
        host.Weather.ApiKey = "secret";
        host.Weather.Gust = 9;
        await host.FlushAsync();

        // Assert
        Assert.Equal("alice@example.com", AutomationPreview.ResolveVisibleTarget(host.Automation, "email", EmailPath, FixedPermissions.Unrestricted)?.GetValue());
        Assert.Equal(5, host.Blinds.Position);
        Assert.Equal(0, host.Blinds.CloseCount);
        Assert.Null(host.Blinds.Tilt);
        Assert.Equal(0L, host.Rule("email").RunCount);
        Assert.Equal(0L, host.Rule("secret").RunCount);
        Assert.EndsWith("missing " + EmailPath, host.Rule("email").Status);
        Assert.EndsWith("missing /Weather/ApiKey", host.Rule("secret").Status);
    }

    [Fact]
    public async Task WhenAnActionArgumentReadsAUsersEmailOrASecret_ThenItReadsNothing()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation => automation.Rules = Keyed(
            ("notify", On(
                "Notify",
                When("/Weather/Gust > 8"),
                Invoke("/Notifier/SendNotification", ("notification.Message", "Email [{{ " + EmailPath + " | raw }}] key [{{ /Weather/ApiKey | raw }}] gust [{{ /Weather/Gust | raw }}]"))))));
        await AddUserAsync(host);
        host.Weather.ApiKey = "secret";

        // Act
        host.Weather.Gust = 9;
        await host.FlushAsync();

        // Assert
        Assert.Equal("Email [] key [] gust [9]", Assert.Single(host.Notifier.Sent).Message);
    }

    private static async Task AddUserAsync(AutomationTestHost host)
    {
        var authorization = new global::HomeBlaze.Authorization.Authorization();
        authorization.ReplaceUsers(
        [
            new UserSnapshot("alice", "alice@example.com", [BuiltInRoles.ReaderName], IsLocked: false, SignInLockedOutUntil: null, MustChangePassword: false, LastLogin: null, IsBuiltIn: false, HasKey: false, DisplayName: "Alice", IsAdministrator: false)
        ]);
        host.Graph.Add("Authorization", authorization);
        await host.FlushAsync();
    }
}
