using Bunit;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Blazor;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Abstractions.Access;
using HomeBlaze.Components.Abstractions.TimeZones;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;

namespace HomeBlaze.AI.Tests.Blazor;

/// <summary>
/// The agent page shows the chat, the timeline, the activity and the memory, and saves the memory, only to a person who may
/// run the chat operation of the agent, checked again on every send and save.
/// </summary>
public sealed class AgentPageTests : WidgetAccessTestBase
{
    private const string SecretText = "the freezer code is 1234";

    private AgentTestContext<FakeProvider> _test = null!;

    public override async Task InitializeAsync()
    {
        _test = await AgentTestContext.StartAsync(
            agent => agent.Roles = [BuiltInRoles.OperatorName],
            options: new AgentTestOptions { HasMethodProperties = true, CustomRoles = [AgentChatPermissionTests.AgentChatRole] });
        await _test.Agent.ChatAsync(SecretText, CancellationToken.None);
        await _test.Agent.Memory.UpdateAsync([AgentMemoryChange.Set("secret/key", "secret value")], CancellationToken.None);
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();
        Services.AddSingleton(_test.Services.AuthorizationService);
    }

    protected override async ValueTask DisposeFixturesAsync() => await _test.DisposeAsync();

    private LlmAgent Agent => _test.Agent;

    private RegisteredSubjectProperty ChatMember => Agent.TryGetMethodMember(nameof(LlmAgent.ChatAsync))!;

    [Fact]
    public void WhenAnOperatorWithoutAgentChatOpensAnAgent_ThenChatAndHistoryAreHidden()
    {
        // Arrange
        UsePerson(BuiltInRoles.OperatorName);

        // Act
        var page = RenderPage();
        var chat = page.Markup;
        SelectTab(page, "Activity");
        var activity = page.Markup;
        SelectTab(page, "Memory");
        var memory = page.Markup;

        // Assert
        Assert.DoesNotContain(SecretText, chat);
        Assert.Empty(page.FindAll("[data-testid='agent-timeline-row']"));
        Assert.Empty(page.FindAll("textarea"));
        Assert.Contains(AgentChatTab.RefusalText, chat);
        Assert.DoesNotContain("agent-runs", activity);
        Assert.Contains(AgentChatTab.RefusalText, activity);
        Assert.DoesNotContain("secret/key", memory);
        Assert.Contains(AgentChatTab.RefusalText, memory);
        Assert.True(page.Find("[data-testid='agent-new-conversation']").HasAttribute("disabled"));
        Assert.True(page.Find("[data-testid='agent-run-now']").HasAttribute("disabled"));
    }

    [Fact]
    public void WhenAReaderWithAgentChatOpensAnAgent_ThenTheTimelineActivityAndMemoryShow()
    {
        // Arrange
        UsePerson(BuiltInRoles.ReaderName, AgentChatPermissionTests.AgentChatRole.Name);

        // Act
        var page = RenderPage();
        var chat = page.Markup;
        SelectTab(page, "Activity");
        var activity = page.Markup;
        SelectTab(page, "Memory");
        var memory = page.Markup;

        // Assert
        Assert.Contains(SecretText, chat);
        Assert.DoesNotContain(AgentChatTab.RefusalText, chat);
        Assert.Contains("agent-runs", activity);
        Assert.Contains("secret/key", memory);
    }

    [Fact]
    public void WhenAgentChatIsRevokedWhileTheChatIsOpen_ThenSendingIsRefused()
    {
        // Arrange
        var tab = Render<AgentChatTab>(parameters => parameters.Add(component => component.Agent, Agent));
        tab.Find("textarea").Input("open the door");
        Permissions.CannotInvoke.Add(ChatMember);

        // Act
        tab.Find("[data-testid='agent-chat-send']").Click();

        // Assert
        Assert.Equal([SecretText, "[quiet] nothing new"], Agent.Timeline.Entries.Select(entry => entry.Text));
        Assert.Contains(AgentChatTab.RefusalText, tab.Markup);
        Assert.Empty(tab.FindAll("textarea"));
    }

    [Fact]
    public void WhenAgentChatIsTakenAwayBetweenTheCheckOfTheTabAndTheInvocation_ThenTheInvokerRefusesTheMessage()
    {
        // Arrange: the tab's own check passes, the check of the invoker right before the turn does not.
        var tab = Render<AgentChatTab>(parameters => parameters.Add(component => component.Agent, Agent));
        tab.Find("textarea").Input("open the door");
        var checks = 0;
        Permissions.InvokeChecking = member =>
        {
            if (member == ChatMember && ++checks == 2)
            {
                Permissions.CannotInvoke.Add(ChatMember);
            }
        };

        // Act
        tab.Find("[data-testid='agent-chat-send']").Click();

        // Assert
        Assert.Equal(2, checks);
        Assert.Equal([SecretText, "[quiet] nothing new"], Agent.Timeline.Entries.Select(entry => entry.Text));
        tab.WaitForAssertion(() => Assert.Contains(AgentChatTab.RefusalText, tab.Markup));
    }

    [Fact]
    public void WhenAPersonWithoutAgentChatOpensAnAgent_ThenTheHeaderHidesItsStatus()
    {
        // Arrange
        UsePerson(BuiltInRoles.OperatorName);

        // Act
        var page = RenderPage();

        // Assert
        Assert.Empty(page.FindAll("[data-testid='agent-status']"));
        Assert.DoesNotContain(LlmAgent.WaitingStatusMessage, page.Markup);
        Assert.Contains(Agent.Title!, page.Markup);
    }

    [Fact]
    public void WhenAPersonWithAgentChatOpensAnAgent_ThenTheHeaderShowsItsStatus()
    {
        // Arrange
        UsePerson(BuiltInRoles.ReaderName, AgentChatPermissionTests.AgentChatRole.Name);

        // Act
        var page = RenderPage();

        // Assert
        Assert.Contains("Idle", page.Find("[data-testid='agent-status']").TextContent);
    }

    [Fact]
    public void WhenTheMemoryEditorSavesWithoutAgentChat_ThenItIsRefused()
    {
        // Arrange
        var page = RenderPage();
        SelectTab(page, "Memory");
        page.Find("[data-testid='agent-memory-add']").Click();
        page.Find("[data-testid='agent-memory-key'] input").Input("preferences/quiet-hours");
        page.Find("[data-testid='agent-memory-value'] textarea").Input("22:00 to 07:00");
        Permissions.CannotInvoke.Add(ChatMember);

        // Act
        page.Find("[data-testid='agent-memory-save']").Click();

        // Assert
        Assert.Equal(["secret/key"], Agent.Memory.GetSnapshot().Entries.Select(entry => entry.Key));
        Assert.Contains(AgentChatTab.RefusalText, page.Markup);
    }

    [Fact]
    public void WhenAPersonSendsAMessage_ThenItRunsThroughTheChatOperation()
    {
        // Arrange
        var tab = Render<AgentChatTab>(parameters => parameters.Add(component => component.Agent, Agent));
        tab.Find("textarea").Input("hello");

        // Act
        tab.Find("[data-testid='agent-chat-send']").Click();

        // Assert
        tab.WaitForAssertion(() => Assert.Equal(4, Agent.Timeline.Entries.Count));
        Assert.Equal("hello", Agent.Timeline.Entries[2].Text);
    }

    [Fact]
    public void WhenAgentChatIsTakenAway_ThenTheChatInputFollows()
    {
        // Arrange
        var tab = Render<AgentChatTab>(parameters => parameters.Add(component => component.Agent, Agent));

        // Act
        Permissions.CannotInvoke.Add(ChatMember);
        Permissions.RaiseChanged();

        // Assert
        tab.WaitForAssertion(() => Assert.Empty(tab.FindAll("textarea")));
        Assert.Contains(AgentChatTab.RefusalText, tab.Markup);
    }

    [Fact]
    public async Task WhenTheTabIsDisposed_ThenItStopsListeningToPermissionChanges()
    {
        // Arrange
        Render<AgentChatTab>(parameters => parameters.Add(component => component.Agent, Agent));
        Assert.Equal(1, Permissions.ChangedSubscriberCount);

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.Equal(0, Permissions.ChangedSubscriberCount);
    }

    [Fact]
    public void WhenNewConversationIsClickedAfterItWasTakenAwayWithoutANotification_ThenItIsRefusedAndNothingIsReset()
    {
        // Arrange
        var dialogs = Render<MudDialogProvider>();
        var page = RenderPage();
        var button = page.Find("[data-testid='agent-new-conversation']");
        Assert.False(button.HasAttribute("disabled"));
        Permissions.CannotInvoke.Add(Agent.TryGetRegisteredProperty(LlmAgent.NewConversationMemberName)!);

        // Act
        button.Click();

        // Assert
        dialogs.WaitForAssertion(() => Assert.Contains(AccessDeniedTexts.Title, dialogs.Markup));
        Assert.DoesNotContain(Agent.Timeline.Entries, entry => entry.Kind == AgentTimelineEntryKind.Divider);
    }

    [Fact]
    public void WhenTheRefusalClears_ThenTheEnterListenerIsAttachedAgain()
    {
        // Arrange
        var module = JSInterop.SetupModule("./_content/HomeBlaze.AI.Blazor/AgentChatTab.razor.js");
        module.Mode = JSRuntimeMode.Loose;
        module.SetupModule("attachEnterToSend", _ => true).Mode = JSRuntimeMode.Loose;
        Permissions.CannotInvoke.Add(ChatMember);
        var tab = Render<AgentChatTab>(parameters => parameters.Add(component => component.Agent, Agent));
        var attachCallsWhileRefused = module.Invocations["attachEnterToSend"].Count;

        // Act
        Permissions.CannotInvoke.Clear();
        Permissions.RaiseChanged();
        tab.WaitForAssertion(() => Assert.NotEmpty(tab.FindAll("textarea")));

        // Assert
        Assert.Equal(0, attachCallsWhileRefused);
        tab.WaitForAssertion(() => Assert.Single(module.Invocations["attachEnterToSend"]));
    }

    // Decides as a signed-in person holding the roles, with the roles of this graph.
    private void UsePerson(params string[] roles) =>
        Services.AddSingleton<IUserPermissions>(
            PrincipalPermissions.Create(_test.Services.AuthorizationService, roles, PrincipalKind.Person, isAdministrator: false));

    private IRenderedComponent<AgentPage> RenderPage() =>
        Render<AgentPage>(parameters => parameters.Add(component => component.Subject, Agent));

    private static void SelectTab(IRenderedComponent<AgentPage> page, string text) =>
        page.FindAll(".mud-tab").First(tab => tab.TextContent.Contains(text, StringComparison.Ordinal)).Click();
}
