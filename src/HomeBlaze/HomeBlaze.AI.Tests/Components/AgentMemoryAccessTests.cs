using Bunit;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Components;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using HomeBlaze.Components.Abstractions.TimeZones;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Abstractions;
using Xunit;

namespace HomeBlaze.AI.Tests.Components;

/// <summary>
/// The memory steers the runs of an agent, so a person changes it only under the rule of the chat: they may run its chat
/// operation.
/// </summary>
public sealed class AgentMemoryAccessTests : BunitContext, IAsyncLifetime
{
    private readonly AgentMemory _memory = new(filePath: null, TimeProvider.System);
    private readonly TestUserPermissions _permissions = new();
    private readonly LlmAgent _agent;

    public AgentMemoryAccessTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton<ITimeZoneDisplay, TimeZoneDisplayService>();

        // Attached with its operations, so that its chat member exists.
        var root = new AgentTestRoot(AgentTestContext.CreateContext(withMethodProperties: true));
        _agent = AgentTestContext.CreateAgent(AgentTestContext.CreateServices(root));
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = _agent };
    }

    public Task InitializeAsync() => _memory.UpdateAsync([AgentMemoryChange.Set("alerts/freezer", "notified")], CancellationToken.None);

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    [Fact]
    public async Task WhenThePersonMayNotChat_ThenTheMemoryCannotBeChanged()
    {
        // Arrange
        var editor = CreateEditor(mayChat: false);
        var entry = _memory.GetSnapshot().Entries[0];

        // Act
        editor.StartAdd();
        var isEditing = editor.IsEditing;
        await editor.DeleteAsync(entry);

        // Assert
        Assert.False(isEditing);
        Assert.Equal(AgentChatTab.RefusalText, editor.Refusal);
        Assert.Equal(editor.Refusal, editor.Error);
        Assert.Equal(["alerts/freezer"], _memory.GetSnapshot().Entries.Select(item => item.Key));
    }

    [Fact]
    public async Task WhenTheChatIsTakenAwayWhileEditing_ThenSavingChangesNothing()
    {
        // Arrange
        var editor = CreateEditor(mayChat: true);
        editor.StartAdd();
        editor.Key = "preferences/quiet-hours";
        editor.Value = "22:00 to 07:00";

        // Act
        _permissions.CannotInvoke.Add(GetChatMember());
        await editor.SaveAsync();

        // Assert
        Assert.NotNull(editor.Error);
        Assert.Equal(["alerts/freezer"], _memory.GetSnapshot().Entries.Select(item => item.Key));
    }

    [Fact]
    public async Task WhenThePersonMayChat_ThenTheMemoryCanBeChanged()
    {
        // Arrange
        var editor = CreateEditor(mayChat: true);
        editor.StartAdd();
        editor.Key = "preferences/quiet-hours";
        editor.Value = "22:00 to 07:00";

        // Act
        await editor.SaveAsync();

        // Assert
        Assert.Null(editor.Refusal);
        Assert.Null(editor.Error);
        Assert.Equal(2, _memory.GetSnapshot().Entries.Length);
    }

    [Fact]
    public void WhenThePersonMayNotChat_ThenTheMemoryTabIsReadOnly()
    {
        // Arrange
        var editor = CreateEditor(mayChat: false);

        // Act
        var tab = Render<AgentMemoryTab>(parameters => parameters.Add(component => component.MemoryEditor, editor));

        // Assert
        Assert.True(tab.Find("[data-testid='agent-memory-add']").HasAttribute("disabled"));
        Assert.Empty(tab.FindAll("button[aria-label^='Edit ']"));
        Assert.Empty(tab.FindAll("button[aria-label^='Delete ']"));
        Assert.Equal(AgentChatTab.RefusalText, tab.Find("[data-testid='agent-memory-refusal']").TextContent);
    }

    [Fact]
    public void WhenThePersonMayChat_ThenTheMemoryTabCanBeEdited()
    {
        // Arrange
        var editor = CreateEditor(mayChat: true);

        // Act
        var tab = Render<AgentMemoryTab>(parameters => parameters.Add(component => component.MemoryEditor, editor));

        // Assert
        Assert.False(tab.Find("[data-testid='agent-memory-add']").HasAttribute("disabled"));
        Assert.Single(tab.FindAll("button[aria-label^='Edit ']"));
        Assert.Empty(tab.FindAll("[data-testid='agent-memory-refusal']"));
    }

    private RegisteredSubjectProperty GetChatMember() => _agent.TryGetMethodMember(nameof(LlmAgent.ChatAsync))!;

    // The editor as the agent page creates it, for a person who may or may not run the chat operation.
    private AgentMemoryEditor CreateEditor(bool mayChat)
    {
        if (!mayChat)
        {
            _permissions.CannotInvoke.Add(GetChatMember());
        }

        return new AgentMemoryEditor(() => _memory, () => AgentChatTab.GetRefusal(_permissions, _agent));
    }
}
