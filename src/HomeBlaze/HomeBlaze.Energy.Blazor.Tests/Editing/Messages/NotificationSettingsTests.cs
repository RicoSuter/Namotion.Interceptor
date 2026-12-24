using AngleSharp.Dom;
using Bunit;
using HomeBlaze.Energy.Blazor.Tests.Testing;
using HomeBlaze.Energy.Configuration.Notifications;

namespace HomeBlaze.Energy.Blazor.Tests.Editing.Messages;

/// <summary>The section "Notifications" of the dialog.</summary>
public class NotificationSettingsTests
{
    [Fact]
    public async Task WhenTheOwnerChoosesTopics_ThenTheyAreSaved()
    {
        // Arrange
        var installation = CreateInstallation();
        await using var host = new EditorTestHost(installation);
        var before = GetSwitches(host);

        // Act
        await SwitchAsync(host, "Sessions", true);
        await SwitchAsync(host, "Problems", false);
        await host.SaveAsync();

        // Assert
        Assert.Equal([("Problems", true), ("Sessions", false), ("Throttling", false)], before);
        Assert.Equal(NotificationTopics.Sessions, installation.Manager.NotifyAbout);
        Assert.Empty(installation.Manager.NotificationTargets);
    }

    [Fact]
    public async Task WhenOnlySomeShouldGetMessages_ThenTheOwnerChoosesThem()
    {
        // Arrange
        var installation = CreateInstallation();
        await using var host = new EditorTestHost(installation);

        // Act
        await SwitchAsync(host, "HasOwnTargets", true);
        var (isValid, problems) = (host.Editor.Instance.IsValid, host.GetProblems());
        var names = host.Editor.FindAllById("energy-recipient").Select(recipient => recipient.Text()).ToArray();
        await host.Editor.FindAll("[data-testid=energy-recipient] input")[1].ChangeAsync(true);
        await host.SaveAsync();

        // Assert
        Assert.Equal((false, "Who gets the messages"), (isValid, Assert.Single(problems)));
        Assert.Equal(["First phone", "Second phone"], names);
        Assert.Equal(["/Second"], installation.Manager.NotificationTargets);
    }

    [Fact]
    public async Task WhenAChosenRecipientIsGone_ThenItIsStillThereUntilItIsRemoved()
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Manager.NotificationTargets = ["/Old", "/First"];
        await using var host = new EditorTestHost(installation);

        // Act
        var names = host.Editor.FindAllById("energy-recipient").Select(recipient => recipient.Text()).ToArray();
        await host.SaveAsync();
        var kept = installation.Manager.NotificationTargets;
        await host.Editor.InvokeAsync(() => host.Editor.FindAll("[data-testid=energy-recipient] input")[2].ChangeAsync(false));
        await host.SaveAsync();

        // Assert
        Assert.Equal(["First phone", "Second phone", "/Old (not found)"], names);
        Assert.Equal(["/Old", "/First"], kept);
        Assert.Equal(["/First"], installation.Manager.NotificationTargets);
    }

    [Fact]
    public async Task WhenEverybodyGetsThemAgain_ThenNoRecipientIsSaved()
    {
        // Arrange
        var installation = CreateInstallation();
        installation.Manager.NotificationTargets = ["/First"];
        await using var host = new EditorTestHost(installation);

        // Act
        await SwitchAsync(host, "HasOwnTargets", false);
        await host.SaveAsync();

        // Assert
        Assert.Empty(installation.Manager.NotificationTargets);
    }

    [Fact]
    public async Task WhenNobodyCanGetMessages_ThenTheSectionSaysSo()
    {
        // Arrange
        var installation = new TestInstallation();
        installation.Configure();
        await using var host = new EditorTestHost(installation);

        // Act & Assert
        Assert.Contains("Nobody in this installation can get messages yet.", host.Editor.Text("energy-edit-notifications"), StringComparison.Ordinal);
    }

    private static TestInstallation CreateInstallation()
    {
        var installation = new TestInstallation();
        installation.Add("Second", new TestPhone { Title = "Second phone" });
        installation.Add("First", new TestPhone { Title = "First phone" });
        installation.Configure();
        return installation;
    }

    private static (string, bool)[] GetSwitches(EditorTestHost host) =>
        [.. new[] { "Problems", "Sessions", "Throttling" }.Select(topic => (topic, FindSwitch(host, topic).HasAttribute("checked") || FindSwitch(host, topic).IsChecked()))];

    private static Task SwitchAsync(EditorTestHost host, string setting, bool value) => FindSwitch(host, setting).ChangeAsync(value);

    private static IElement FindSwitch(EditorTestHost host, string setting) => host.Editor.Find($"[data-testid=energy-edit-notifications] [data-testid=energy-field-{setting}]") switch
    {
        { LocalName: "input" } input => input,
        var element => element.QuerySelector("input")!
    };
}
