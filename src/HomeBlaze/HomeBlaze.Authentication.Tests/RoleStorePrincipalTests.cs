using HomeBlaze.AI.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Tests.Subjects;
using HomeBlaze.Automation;
using HomeBlaze.Services;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry.Attributes;
using Xunit;

namespace HomeBlaze.Authentication.Tests;

public sealed class RoleStorePrincipalTests : IAsyncLifetime
{
    private AuthenticationTestGraph _graph = null!;
    private RecordingFolder _folder = null!;

    public async Task InitializeAsync()
    {
        _graph = await AuthenticationTestGraph.CreateAsync();
        _folder = new RecordingFolder();
        _graph.Root.Children = new Dictionary<string, IInterceptorSubject>(_graph.Root.Children) { ["Agents"] = _folder };
    }

    public async Task DisposeAsync() => await _graph.DisposeAsync();

    [Fact]
    public async Task WhenARoleIsRenamed_ThenTheAgentsNamingItGetTheNewNameAndTheirConfigurationIsWritten()
    {
        // Arrange
        await SaveRoleAsync("family");
        var family = CreateAgent("Family helper", ["family", BuiltInRoles.ReaderName]);
        var other = CreateAgent("Other helper", [BuiltInRoles.OperatorName]);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Family"] = family, ["Other"] = other };

        // Act
        var result = await _graph.RoleStore.RenameRoleAsync("family", "household", CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Null(result.Warning);
        Assert.Equal(["household", BuiltInRoles.ReaderName], family.Roles);
        Assert.Equal([BuiltInRoles.OperatorName], other.Roles);
        Assert.Equal([family], _folder.Written);
        Assert.Empty(_graph.AuthorizationService.GetPrincipalsNaming("family"));
        Assert.Empty(_graph.AuthorizationService.GetPrincipalsNaming("HOUSEHOLD"));
        Assert.Equal<IPrincipal>([family], _graph.AuthorizationService.GetPrincipalsNaming("household"));
    }

    [Fact]
    public async Task WhenTheConfigurationOfAnAgentIsNotWritten_ThenTheRenameNamesTheAgent()
    {
        // Arrange
        await SaveRoleAsync("family");
        var family = CreateAgent("Helper", ["family"]);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Family"] = family };
        _folder.IsWriting = false;

        // Act
        var result = await _graph.RoleStore.RenameRoleAsync("family", "household", CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Contains("Helper", result.Warning);
        Assert.Contains("could not be saved everywhere", result.Warning);
        Assert.Equal(["household"], family.Roles);
        Assert.Equal(["household"], await _graph.GetStoredRoleNamesAsync());
    }

    [Fact]
    public async Task WhenOnePrincipalCannotBeSaved_ThenTheOthersAreStillRenamedAndSaved()
    {
        // Arrange
        await SaveRoleAsync("family");
        var agent = CreateAgent("Helper", ["family"]);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Helper"] = agent };
        var unsaved = _graph.AddPrincipal(["family"]);

        // Act
        var result = await _graph.RoleStore.RenameRoleAsync("family", "household", CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Contains(nameof(TestPrincipal), result.Warning);
        Assert.DoesNotContain("Helper", result.Warning);
        Assert.Equal(["household"], agent.Roles);
        Assert.Equal(["household"], unsaved.Roles);
        Assert.Equal([agent], _folder.Written);
    }

    [Fact]
    public async Task WhenAnAgentNamesARole_ThenDeletingItIsRefused()
    {
        // Arrange
        await SaveRoleAsync("family");
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Family"] = CreateAgent("Helper", ["family"]) };

        // Act
        var result = await _graph.RoleStore.DeleteRoleAsync("family", _graph.RoleStore.GetConcurrencyStamp("family"), CancellationToken.None);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal("The role 'family' is used by users, agents or automations; remove it from them first.", result.Error);
        Assert.Equal(["family"], await _graph.GetStoredRoleNamesAsync());
    }

    [Fact]
    public async Task WhenASaveWouldBreakAnAgent_ThenTheRefusalNamesTheAgent()
    {
        // Arrange
        await _graph.RoleStore.SaveRoleAsync(null, new AuthorizationRole { Name = "family", Includes = [BuiltInRoles.ReaderName] }, null, CancellationToken.None);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Kitchen"] = CreateAgent("Kitchen helper", ["family"]) };

        // Act
        var result = await _graph.RoleStore.SaveRoleAsync(
            "family",
            new AuthorizationRole { Name = "family", Includes = ["missing"] },
            _graph.RoleStore.GetConcurrencyStamp("family"),
            CancellationToken.None);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Contains("Kitchen helper", result.Error);
        Assert.Equal([BuiltInRoles.ReaderName], _graph.Authorization.Roles["family"].Includes);
    }

    [Fact]
    public async Task WhenARoleIsRenamed_ThenTheAutomationsNamingItGetTheNewNameAndTheirConfigurationIsWritten()
    {
        // Arrange
        await SaveRoleAsync("family");
        using var automation = CreateAutomation("Storm", ["family", BuiltInRoles.ReaderName]);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Storm"] = automation };

        // Act
        var result = await _graph.RoleStore.RenameRoleAsync("family", "household", CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Null(result.Warning);
        Assert.Equal(["household", BuiltInRoles.ReaderName], automation.Roles);
        Assert.Equal([automation], _folder.Written);
        Assert.Null(AutomationTargets.GetPermissions(automation, automation.Roles).Error);
    }

    [Fact]
    public async Task WhenTheConfigurationOfAnAutomationIsNotWritten_ThenTheRenameNamesItAndTheSavedNameAllowsNothing()
    {
        // Arrange
        await SaveRoleAsync("family");
        using var automation = CreateAutomation("Storm", ["family"]);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Storm"] = automation };
        _folder.IsWriting = false;

        // Act
        var result = await _graph.RoleStore.RenameRoleAsync("family", "household", CancellationToken.None);

        // Assert
        Assert.True(result.Succeeded, result.Error);
        Assert.Contains("Storm", result.Warning);
        Assert.Equal(["household"], automation.Roles);
        Assert.NotNull(AutomationTargets.GetPermissions(automation, ["family"]).Error);
    }

    [Fact]
    public async Task WhenAnAutomationNamesARole_ThenDeletingItIsRefused()
    {
        // Arrange
        await SaveRoleAsync("family");
        using var automation = CreateAutomation("Storm", ["family"]);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Storm"] = automation };

        // Act
        var result = await _graph.RoleStore.DeleteRoleAsync("family", _graph.RoleStore.GetConcurrencyStamp("family"), CancellationToken.None);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Equal("The role 'family' is used by users, agents or automations; remove it from them first.", result.Error);
        Assert.Equal(["family"], await _graph.GetStoredRoleNamesAsync());
    }

    [Fact]
    public async Task WhenASaveWouldBreakAnAutomation_ThenTheRefusalNamesTheAutomation()
    {
        // Arrange
        await _graph.RoleStore.SaveRoleAsync(null, new AuthorizationRole { Name = "family", Includes = [BuiltInRoles.ReaderName] }, null, CancellationToken.None);
        using var automation = CreateAutomation("Storm", ["family"]);
        _folder.Children = new Dictionary<string, IInterceptorSubject> { ["Storm"] = automation };

        // Act
        var result = await _graph.RoleStore.SaveRoleAsync(
            "family",
            new AuthorizationRole { Name = "family", Includes = ["missing"] },
            _graph.RoleStore.GetConcurrencyStamp("family"),
            CancellationToken.None);

        // Assert
        Assert.False(result.Succeeded);
        Assert.Contains("Storm", result.Error);
        Assert.Equal([BuiltInRoles.ReaderName], _graph.Authorization.Roles["family"].Includes);
    }

    private async Task SaveRoleAsync(string name)
    {
        var result = await _graph.RoleStore.SaveRoleAsync(null, new AuthorizationRole { Name = name }, null, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    // The agent keeps the services it is given until a turn runs, so an agent that never starts needs only the
    // authorization service, which applying its configuration asks.
    private LlmAgent CreateAgent(string name, string[] roles) =>
        new(new AgentServices(null!, new AgentTurnTokenRegistry(), null!, TimeProvider.System, _graph.AuthorizationService), NullLogger<LlmAgent>.Instance)
        {
            Name = name,
            Roles = roles
        };

    // Not started, so applying its configuration only marks it as changed.
    private Automation.Automation CreateAutomation(string name, string[] roles) =>
        new(
            new SubjectPathResolver(((IInterceptorSubject)_graph.Root).Context, () => _graph.Root),
            TimeProvider.System,
            _graph.AuthorizationService,
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<Automation.Automation>.Instance)
        {
            Name = name,
            Roles = roles
        };
}

/// <summary>A folder that records the subjects whose configuration it is asked to write.</summary>
[InterceptorSubject]
public partial class RecordingFolder : IConfigurationWriter
{
    public RecordingFolder()
    {
        Children = new Dictionary<string, IInterceptorSubject>();
    }

    [InlinePaths]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    /// <summary>Whether a write succeeds.</summary>
    public bool IsWriting { get; set; } = true;

    public List<IInterceptorSubject> Written { get; } = [];

    public Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        Written.Add(subject);
        return Task.FromResult(IsWriting);
    }
}
