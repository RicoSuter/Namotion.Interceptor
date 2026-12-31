using HomeBlaze.AI.OpenAi.Components;
using Xunit;

namespace HomeBlaze.AI.OpenAi.Tests;

public class OpenAiApiLabelsTests
{
    [Theory]
    [InlineData(OpenAiApi.ChatCompletions, "Chat Completions")]
    [InlineData(OpenAiApi.Responses, "Responses (preview)")]
    public void WhenAnApiIsFormatted_ThenItsLabelIsReturned(OpenAiApi api, string expected)
    {
        // Act
        var label = OpenAiApiLabels.Format(api);

        // Assert
        Assert.Equal(expected, label);
    }
}
