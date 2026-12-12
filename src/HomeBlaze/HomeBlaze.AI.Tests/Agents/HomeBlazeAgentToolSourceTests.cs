using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.AI.Tests.Mcp;
using HomeBlaze.Authorization;
using Namotion.Interceptor;
using Namotion.Interceptor.Authorization;
using Namotion.Interceptor.Registry;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class HomeBlazeAgentToolSourceTests
{
    [Fact]
    public void WhenTheReadCheckIsAsked_ThenItAnswersWhatGetPropertyAnswers()
    {
        // Arrange
        var cellar = new TestThing { Name = "Cellar", Temperature = 18 };
        var kitchen = new TestThing { Name = "Kitchen", Temperature = 21 };
        var context = AgentTestContext.CreateContext();
        var root = new AgentTestRoot(context)
        {
            Children = new Dictionary<string, IInterceptorSubject>
            {
                ["Authorization"] = new Authorization.Authorization
                {
                    Roles = new Dictionary<string, Role>
                    {
                        ["nocellar"] = new()
                        {
                            Includes = [BuiltInRoles.OperatorName],
                            Deny = [new PermissionRule { Paths = ["Devices/Cellar/**"], Actions = [PermissionAction.Read] }]
                        }
                    }
                },
                ["Devices"] = new AgentTestRoot
                {
                    Children = new Dictionary<string, IInterceptorSubject> { ["Cellar"] = cellar, ["Kitchen"] = kitchen }
                }
            }
        };
        using var authorizationService = new AuthorizationService(context, () => root);
        var accessPolicy = McpAuthorization.GetAccessPolicy(authorizationService, ["nocellar"]);

        // Act
        var canRead = HomeBlazeAgentToolSource.CreateReadCheck(accessPolicy, root);

        // Assert
        Assert.False(canRead(cellar.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!));
        Assert.True(canRead(kitchen.TryGetRegisteredSubject()!.TryGetProperty(nameof(TestThing.Temperature))!));
    }
}
