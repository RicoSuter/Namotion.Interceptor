using System.Collections.Immutable;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Automation.Expressions;
using HomeBlaze.Automation.Tests.Testing;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using static HomeBlaze.Automation.Tests.Testing.RuleBuilder;

namespace HomeBlaze.Automation.Tests;

/// <summary>
/// What the conditions and action arguments of a running automation read: every value its paths name, whatever its
/// roles, except what the system rules of non-human principals deny, such as secrets and the private details of users.
/// Previews and Test now read only what both the run and the viewer read.
/// </summary>
public class ConditionReadTests
{
    private const string EmailPath = "/Authorization/Users[alice]/Email";
    private const string DisplayNamePath = "/Authorization/Users[alice]/DisplayName";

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
        Assert.Equal("alice@example.com", host.Graph.Resolver.ResolveTarget(EmailPath, host.Rule("email"), FixedPermissions.Unrestricted)?.GetValue());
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

    [Fact]
    public async Task WhenAConditionReadsTheDisplayNameOfAUserThatItsRolesDoNotRead_ThenItFiresWhileAConditionOnTheEmailDoesNot()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation =>
        {
            automation.Roles = [BuiltInRoles.OperatorName];
            automation.Rules = Keyed(
                ("name", On("Name", When(DisplayNamePath + " == 'Alice'"), Set("/Blinds/Position", "5"))),
                ("email", On("Email", When(EmailPath + " == 'alice@example.com'"), Invoke("/Blinds/Close"))));
        });

        // Act
        await AddUserAsync(host);

        // Assert
        var displayName = host.Graph.Resolver.ResolveTarget(DisplayNamePath, host.Rule("name"), FixedPermissions.Unrestricted)!;
        Assert.False(AutomationTargets.GetPermissions(host.Automation, [BuiltInRoles.OperatorName]).CanRead(displayName));
        Assert.Equal(5, host.Blinds.Position);
        Assert.Equal(1L, host.Rule("name").RunCount);
        Assert.Equal(0, host.Blinds.CloseCount);
        Assert.Equal(0L, host.Rule("email").RunCount);
    }

    [Fact]
    public async Task WhenAViewerWhoReadsEverythingPreviewsOrTestsARule_ThenTheyGetOnlyWhatTheRunReads()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation => automation.Rules = Keyed(
            ("notify", On(
                "Notify",
                When("/Weather/Gust > 8"),
                Invoke("/Notifier/SendNotification", ("notification.Message", "Email [{{ " + EmailPath + " | raw }}] name [{{ " + DisplayNamePath + " | raw }}]"))))));
        await AddUserAsync(host);
        host.Weather.ApiKey = "secret";
        host.Weather.Gust = 9;
        Assert.True(AutomationValidator.TryParseExpression(EmailPath, allowsEvent: false, out var email, out var emailError), emailError);
        Assert.True(AutomationValidator.TryParseExpression(DisplayNamePath, allowsEvent: false, out var name, out var nameError), nameError);
        Assert.True(AutomationValidator.TryParseTemplate("key [{{ /Weather/ApiKey | raw }}] name [{{ " + DisplayNamePath + " | raw }}]", allowsEvent: false, out var template, out var templateError), templateError);

        // Act
        var emailPreview = AutomationPreview.Evaluate(host.Automation, "notify", email, FixedPermissions.Unrestricted);
        var namePreview = AutomationPreview.Evaluate(host.Automation, "notify", name, FixedPermissions.Unrestricted);
        var rendered = AutomationPreview.Render(host.Automation, "notify", template, FixedPermissions.Unrestricted);
        var emailTarget = AutomationPreview.ResolveReadableTarget(host.Automation, "notify", EmailPath, FixedPermissions.Unrestricted);
        var nameTarget = AutomationPreview.ResolveReadableTarget(host.Automation, "notify", DisplayNamePath, FixedPermissions.Unrestricted);
        var test = host.Rule("notify").TestNow(FixedPermissions.Unrestricted);

        // Assert
        Assert.Null(emailPreview.Value);
        Assert.Equal("Alice", namePreview.Value);
        Assert.Equal("key [] name [Alice]", rendered);
        Assert.Null(emailTarget);
        Assert.NotNull(nameTarget);
        Assert.Equal(["/Notifier/SendNotification(notification.Message: \"Email [] name [Alice]\")"], test.Actions.ToArray());
    }

    [Fact]
    public async Task WhenAViewerWhoReadsEverythingPreviewsTheOrderOfAFolderThroughAnExpression_ThenItNamesOnlyTheChildrenTheRunReads()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation => automation.Rules = Keyed(
            ("gust", On("Gust", When("/Weather/Gust > 8"), Set("/Blinds/Position", "5")))));
        var folder = new TestOrderedFolder
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Sensor"] = new TestSensor { Gust = 1 }, ["Agent"] = new TestAgent { Status = "Idle" } },
            ChildOrder = ["Agent", "Sensor"]
        };
        host.Graph.Add("Folder", folder);
        await host.FlushAsync();
        var childOrder = folder.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestOrderedFolder.ChildOrder))!;
        Assert.True(AutomationValidator.TryParseExpression("/Folder/ChildOrder", allowsEvent: false, out var expression, out var error), error);

        // Act
        var viewerValue = ((IUserPermissions)FixedPermissions.Unrestricted).GetValue(childOrder);
        var previewValue = AutomationPreview.Evaluate(host.Automation, "gust", expression, FixedPermissions.Unrestricted).Value;

        // Assert
        Assert.Equal(["Agent", "Sensor"], Assert.IsType<ImmutableArray<string>>(viewerValue).ToArray());
        Assert.Equal(["Sensor"], Assert.IsType<ImmutableArray<string>>(previewValue).ToArray());
    }

    [Fact]
    public async Task WhenThePermissionsThatAutomationsReadWithAreAskedToWriteOrCall_ThenTheyRefuseWhileTheyRead()
    {
        // Arrange
        await using var host = await AutomationTestHost.StartAsync(automation => automation.Rules = Keyed(
            ("gust", On("Gust", When("/Weather/Gust > 8"), Set("/Blinds/Position", "5")))));
        var permissions = UnattendedReadPermissions.For(host.Automation.AuthorizationService);
        var blinds = host.Blinds.TryGetRegisteredSubject()!;
        var position = blinds.TryGetProperty(nameof(TestBlinds.Position))!;
        var close = blinds.TryGetProperty(nameof(TestBlinds.Close))!;

        // Act
        var canRead = permissions.CanRead(position);
        var canWrite = permissions.CanWrite(position);
        var canInvoke = permissions.CanInvoke(close);
        var canWriteMetadata = permissions.CanWriteMetadata(blinds, nameof(TestBlinds.Position));
        var canAdminister = permissions.CanAdminister(position);

        // Assert
        Assert.True(canRead);
        Assert.False(canWrite);
        Assert.False(canInvoke);
        Assert.False(canWriteMetadata);
        Assert.False(canAdminister);
        Assert.False(permissions.IsFullAdministrator);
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
