using Bunit;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Components;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MudBlazor;
using MudBlazor.Services;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking;
using Xunit;

namespace HomeBlaze.AI.Tests.Components;

public sealed class AgentEditComponentTests : BunitContext, IAsyncLifetime
{
    // The graph has a custom role whose name breaks the name rule, so it cannot be used.
    private readonly AgentServices _services = AgentTestContext.CreateServices(CreateRootWithUnusableRole());

    public AgentEditComponentTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Services.AddSingleton(_services.AuthorizationService);
        Render<MudPopoverProvider>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    // MudBlazor's services only dispose asynchronously, which xUnit 2 calls through IAsyncLifetime alone.
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    [Fact]
    public void WhenTheAgentHasRoles_ThenTheyAreShownAsChips()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.ReaderName, BuiltInRoles.OperatorName] };

        // Act
        var component = RenderEditComponent(agent);

        // Assert
        Assert.Equal(
            [BuiltInRoles.ReaderName, BuiltInRoles.OperatorName],
            component.FindAll("[data-testid^='agent-edit-role-']").Select(chip => chip.TextContent.Trim()));
    }

    [Fact]
    public async Task WhenARoleIsSelectedAndSaved_ThenTheAgentHasIt()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance);
        var component = RenderEditComponent(agent);
        var select = component.FindComponent<MudSelect<string>>();

        // Act
        await component.InvokeAsync(() => select.Instance.SelectedValuesChanged.InvokeAsync([BuiltInRoles.OperatorName, BuiltInRoles.ReaderName]));
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.True(component.Instance.IsValid);
        Assert.Equal([BuiltInRoles.ReaderName, BuiltInRoles.OperatorName], agent.Roles);
    }

    [Fact]
    public void WhenARoleIsUnknown_ThenItIsShownAsAnErrorChip()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.ReaderName, "ghost"] };

        // Act
        var component = RenderEditComponent(agent);

        // Assert
        var chip = component.Find("[data-testid='agent-edit-role-ghost']");
        Assert.Contains("mud-chip-color-error", chip.ClassName);
        Assert.DoesNotContain("mud-chip-color-error", component.Find("[data-testid='agent-edit-role-reader']").ClassName);
        Assert.Single(component.FindComponents<MudTooltip>(), tooltip => tooltip.Instance.Text == "Unknown role");
    }

    [Fact]
    public void WhenARoleExistsButCannotBeUsed_ThenItIsShownAsAnErrorChipWithTheReason()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance) { Roles = ["kitchen/lights"] };

        // Act
        var component = RenderEditComponent(agent);

        // Assert
        Assert.Contains("mud-chip-color-error", component.Find("[data-testid='agent-edit-role-kitchen/lights']").ClassName);
        var tooltip = Assert.Single(component.FindComponents<MudTooltip>());
        Assert.Equal(NameRules.GetNameError("kitchen/lights", "role name"), tooltip.Instance.Text);
    }

    [Fact]
    public async Task WhenTheLastRoleIsRemoved_ThenSavingIsPrevented()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance);
        var component = RenderEditComponent(agent);
        bool? isValid = null;
        component.Instance.IsValidChanged += value => isValid = value;

        // Act
        await component.Find("[data-testid='agent-edit-role-reader'] .mud-chip-close-button").ClickAsync(new MouseEventArgs());
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(isValid);
        Assert.False(component.Instance.IsValid);
        Assert.True(component.Instance.IsDirty);
        Assert.Contains("Select at least one role", component.Find("[data-testid='agent-edit-roles']").TextContent);
        Assert.Equal([BuiltInRoles.ReaderName], agent.Roles);
    }

    [Fact]
    public async Task WhenAnAgentIsCreated_ThenTheFormIsEnabledAndSavingWritesItsSettings()
    {
        // Arrange: a new agent is not part of the graph yet, so it is not registered.
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance);
        var component = RenderEditComponent(agent, isCreating: true);
        var nameField = component.FindComponents<MudTextField<string>>()[0];

        // Act
        await component.InvokeAsync(() => nameField.Instance.ValueChanged.InvokeAsync("Watcher"));
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.False(component.FindComponent<MudForm>().Instance.Disabled);
        Assert.Equal("Watcher", agent.Name);
    }

    [Fact]
    public void WhenWebToolsAreOnAndTheRolesAllowOperations_ThenTheFormShowsTheActingWarning()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.OperatorName], AllowedTools = ["web_search"] };

        // Act
        var component = RenderEditComponent(agent);

        // Assert
        Assert.Equal(
            "This agent reads the web and may change things or read sensitive data. Text from the web can make it act or send data out; give it fewer roles when it does not need to act.",
            component.Find("[data-testid='agent-edit-web-warning']").TextContent.Trim());
    }

    [Fact]
    public void WhenWebToolsAreOnAndTheRolesOnlyRead_ThenTheFormShowsTheReadingWarning()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.ReaderName], AllowedTools = ["web_fetch"] };

        // Act
        var component = RenderEditComponent(agent);

        // Assert
        Assert.Equal(
            "This agent reads the web. Text from the web can make it send what it reads out, for example in a fetched address; give it only the roles it needs to read.",
            component.Find("[data-testid='agent-edit-web-warning']").TextContent.Trim());
    }

    [Fact]
    public void WhenWebToolsAreOff_ThenNoWarning()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.OperatorName] };

        // Act
        var component = RenderEditComponent(agent);

        // Assert
        Assert.Empty(component.FindAll("[data-testid='agent-edit-web-warning']"));
    }

    [Fact]
    public async Task WhenAWebToolIsSwitchedOnAndSaved_ThenTheAgentHasItAndTheWarningShows()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance);
        var component = RenderEditComponent(agent);
        // The web tools are the only switches of the form, web_search first.
        var webSearch = component.FindComponents<MudSwitch<bool>>()[0];

        // Act
        await component.InvokeAsync(() => webSearch.Instance.ValueChanged.InvokeAsync(true));
        await component.InvokeAsync(() => component.Instance.SaveAsync(CancellationToken.None));

        // Assert
        Assert.Equal(["web_search"], agent.AllowedTools);
        Assert.Single(component.FindAll("[data-testid='agent-edit-web-warning']"));
    }

    [Fact]
    public async Task WhenTheRolesChange_ThenTheDerivedToolsFollowThem()
    {
        // Arrange
        var agent = new LlmAgent(_services, NullLogger<LlmAgent>.Instance);
        var component = RenderEditComponent(agent);
        var select = component.FindComponent<MudSelect<string>>();
        var readerTools = GetDerivedTools(component);

        // Act
        await component.InvokeAsync(() => select.Instance.SelectedValuesChanged.InvokeAsync([BuiltInRoles.OperatorName]));

        // Assert
        Assert.Contains("get_property", readerTools);
        Assert.DoesNotContain("invoke_operation", readerTools);
        Assert.Contains("invoke_operation", GetDerivedTools(component));
        Assert.Contains("edit_markdown", GetDerivedTools(component));
    }

    private static List<string> GetDerivedTools(IRenderedComponent<AgentEditComponent> component) =>
        component.FindAll("[data-testid^='agent-edit-derived-tool-']")
            .Select(tool => tool.GetAttribute("data-testid")!["agent-edit-derived-tool-".Length..])
            .ToList();

    private static AgentTestRoot CreateRootWithUnusableRole()
    {
        var context = InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry();
        var authorization = new Authorization.Authorization();
        authorization.ReplaceRoles([new AuthorizationRole { Name = "kitchen/lights" }]);
        return new AgentTestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject> { ["Authorization"] = authorization }
        };
    }

    private IRenderedComponent<AgentEditComponent> RenderEditComponent(LlmAgent agent, bool isCreating = false) =>
        Render<AgentEditComponent>(parameters => parameters
            .Add(component => component.Subject, agent)
            .Add(component => component.IsCreating, isCreating));
}
