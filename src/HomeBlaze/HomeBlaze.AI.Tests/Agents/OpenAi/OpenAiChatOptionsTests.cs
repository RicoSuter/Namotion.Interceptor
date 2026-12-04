using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Agents.OpenAi;
using Microsoft.Extensions.AI;
using Xunit;

namespace HomeBlaze.AI.Tests.Agents.OpenAi;

public class OpenAiChatOptionsTests
{
    [Theory]
    [InlineData(AgentEffort.Low, ReasoningEffort.Low)]
    [InlineData(AgentEffort.Medium, ReasoningEffort.Medium)]
    [InlineData(AgentEffort.High, ReasoningEffort.High)]
    [InlineData(AgentEffort.ExtraHigh, ReasoningEffort.ExtraHigh)]
    [InlineData(AgentEffort.Max, ReasoningEffort.ExtraHigh)]
    public void WhenAnEffortIsSet_ThenItIsSentAsReasoningEffort(AgentEffort effort, ReasoningEffort expected)
    {
        // Act
        var options = OpenAiChatOptions.Create(OpenAiApi.ChatCompletions, "gpt-test", 2000, effort, []);

        // Assert
        Assert.Equal(expected, options.Reasoning?.Effort);
    }

    [Fact]
    public void WhenNoEffortIsSet_ThenNoReasoningIsSent()
    {
        // Act
        var options = OpenAiChatOptions.Create(OpenAiApi.ChatCompletions, "gpt-test", 2000, null, []);

        // Assert
        Assert.Null(options.Reasoning);
        Assert.Equal("gpt-test", options.ModelId);
        Assert.Equal(2000, options.MaxOutputTokens);
        Assert.Empty(options.Tools!);
    }

    [Fact]
    public void WhenChatCompletionsIsUsed_ThenNoRawRequestIsSet()
    {
        // Act
        var options = OpenAiChatOptions.Create(OpenAiApi.ChatCompletions, "gpt-test", 2000, null, []);
        var summary = OpenAiChatOptions.CreateSummary(OpenAiApi.ChatCompletions, "gpt-test", 1000, null);

        // Assert
        Assert.Null(options.RawRepresentationFactory);
        Assert.Null(summary.RawRepresentationFactory);
    }

    [Fact]
    public void WhenResponsesIsUsed_ThenTurnAndSummaryRequestsAreStateless()
    {
        // Act
        var options = OpenAiChatOptions.Create(OpenAiApi.Responses, "gpt-test", 2000, null, []);
        var summary = OpenAiChatOptions.CreateSummary(OpenAiApi.Responses, "gpt-test", 1000, null);

        // Assert
        Assert.NotNull(options.RawRepresentationFactory);
        Assert.NotNull(summary.RawRepresentationFactory);
    }

    [Fact]
    public void WhenTheSummaryOptionsAreCreatedWithoutAnEffort_ThenTheySendNoReasoningEffort()
    {
        // Act
        var summary = OpenAiChatOptions.CreateSummary(OpenAiApi.ChatCompletions, "gpt-test", 1000, null);

        // Assert
        Assert.Null(summary.Reasoning);
        Assert.Equal("gpt-test", summary.ModelId);
        Assert.Equal(1000, summary.MaxOutputTokens);
    }

    [Fact]
    public void WhenTheSummaryOptionsAreCreatedWithAnEffort_ThenTheySendLowEffort()
    {
        // Act
        var summary = OpenAiChatOptions.CreateSummary(OpenAiApi.ChatCompletions, "gpt-test", 1000, AgentEffort.High);

        // Assert
        Assert.Equal(ReasoningEffort.Low, summary.Reasoning?.Effort);
    }
}
