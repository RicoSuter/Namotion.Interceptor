using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class AgentSystemRuleTests
{
    [Fact]
    public void WhenTheRoleIsEverything_ThenTheSystemRulesDenyEveryActionOnAnAgent()
    {
        // Arrange
        var root = new AgentTestRoot(AgentTestContext.CreateContext());
        var services = AgentTestContext.CreateServices(root);
        var agent = AgentTestContext.CreateAgent(services);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Agent"] = agent };
        var subject = agent.TryGetRegisteredSubject()!;

        // Act
        var policy = services.AuthorizationService.GetPolicy([BuiltInRoles.EverythingName]).Policy;

        // Assert
        Assert.NotEmpty(subject.Properties);
        foreach (var member in subject.Properties)
        {
            foreach (var action in AuthorizationActions.All)
            {
                Assert.False(policy.IsAllowed(member, action), $"{member.Name}: {action}");
            }
        }

        Assert.False(policy.IsReadable(subject));
    }
}
