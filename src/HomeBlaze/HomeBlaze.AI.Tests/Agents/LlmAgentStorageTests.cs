using HomeBlaze.AI.Agents;
using Namotion.Interceptor;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents;

public class LlmAgentStorageTests
{
    [Fact]
    public async Task WhenTheAgentIsRenamed_ThenItKeepsItsMemory()
    {
        // Arrange
        await using var test = await AgentTestContext.StartAsync();
        await test.Agent.Memory.UpdateAsync([AgentMemoryChange.Set("alerts/freezer", "remember the freezer")], CancellationToken.None);

        // Act
        test.Root.Children = new Dictionary<string, IInterceptorSubject> { ["Renamed"] = test.Agent, ["Provider"] = test.Provider };
        await test.RestartAgentAsync();

        // Assert
        Assert.True(File.Exists(test.GetDataFilePath(AgentStorage.MemoryFileName)));
        Assert.Equal("remember the freezer", test.Agent.Memory.GetSnapshot().TryGetEntry("alerts/freezer")?.Value);
    }
}
