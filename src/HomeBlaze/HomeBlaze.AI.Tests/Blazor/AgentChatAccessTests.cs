using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Blazor;
using HomeBlaze.AI.Tests.Agents;
using HomeBlaze.Authorization;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Components.Tests.Access;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HomeBlaze.AI.Tests.Blazor;

public class AgentChatAccessTests
{
    [Fact]
    public void WhenThePersonLacksARoleOfTheAgent_ThenChatIsRefusedWithTheRoleName()
    {
        // Arrange
        var services = AgentTestContext.CreateServices(new AgentTestRoot());
        var agent = new LlmAgent(services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.OperatorName] };

        // Act
        var refusal = AgentChatAccess.GetRefusal(new TestUserPermissions { HeldRoles = [BuiltInRoles.ReaderName] }, agent);

        // Assert
        Assert.NotNull(refusal);
        Assert.Contains(BuiltInRoles.OperatorName, refusal);
    }

    [Fact]
    public void WhenThePersonHoldsARoleWithDenyRulesTheAgentLacks_ThenChatIsRefusedWithThatRole()
    {
        // Arrange
        var services = AgentTestContext.CreateServices(new AgentTestRoot());
        var agent = new LlmAgent(services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.OperatorName] };
        var kid = new TestUserPermissions { HeldRoles = ["kid", BuiltInRoles.OperatorName, BuiltInRoles.ReaderName], RolesWithDenyRules = ["kid"] };

        // Act
        var refusal = AgentChatAccess.GetRefusal(kid, agent);

        // Assert
        Assert.Equal("You can chat with this agent only if it holds your roles with deny rules, so that it cannot do what they deny you. Missing: kid.", refusal);
    }

    [Fact]
    public void WhenThePermissionsDenyEverything_ThenChatIsRefusedNamingTheRolesOfTheAgent()
    {
        // Arrange
        var services = AgentTestContext.CreateServices(new AgentTestRoot());
        var agent = new LlmAgent(services, NullLogger<LlmAgent>.Instance) { Roles = [BuiltInRoles.ReaderName] };

        // Act
        var refusal = AgentChatAccess.GetRefusal(FixedPermissions.DenyAll, agent);

        // Assert
        Assert.Equal("You can chat with this agent only if you hold its roles. Missing: reader.", refusal);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void WhenTheAgentHasNoRoles_ThenOnlyAFullAdministratorMayChat(string roleName)
    {
        // Arrange
        var services = AgentTestContext.CreateServices(new AgentTestRoot());
        var agent = new LlmAgent(services, NullLogger<LlmAgent>.Instance);
        agent.Roles = roleName.Length == 0 ? [] : [roleName];

        // Act
        var personRefusal = AgentChatAccess.GetRefusal(new TestUserPermissions { HeldRoles = [BuiltInRoles.OperatorName, BuiltInRoles.ReaderName] }, agent);
        var administratorRefusal = AgentChatAccess.GetRefusal(new TestUserPermissions { HeldRoles = [BuiltInRoles.EverythingName] }, agent);

        // Assert
        Assert.Equal("You can chat with this agent only if it has roles; ask a full administrator to assign them.", personRefusal);
        Assert.Null(administratorRefusal);
    }

    [Fact]
    public void WhenTheAgentListsARoleTwice_ThenTheRefusalNamesItOnce()
    {
        // Arrange
        var services = AgentTestContext.CreateServices(new AgentTestRoot());
        var agent = new LlmAgent(services, NullLogger<LlmAgent>.Instance) { Roles = ["custom", "custom"] };

        // Act
        var refusal = AgentChatAccess.GetRefusal(new TestUserPermissions { HeldRoles = [BuiltInRoles.ReaderName] }, agent);

        // Assert
        Assert.Equal("You can chat with this agent only if you hold its roles. Missing: custom.", refusal);
    }
}
