using HomeBlaze.AI.Components;
using HomeBlaze.AI.Tests.Agents;
using Xunit;

namespace HomeBlaze.AI.Tests.Components;

public class AgentModelHelpTextTests
{
    [Fact]
    public void WhenTheProviderHasADefaultModel_ThenTheHelpTextNamesItAndTheProvider()
    {
        // Act
        var text = AgentModelHelpText.Format(new FakeProvider { Model = "gemma4:12b" }, providerTitle: "Local Ollama");

        // Assert
        Assert.Equal("Empty: gemma4:12b from Local Ollama.", text);
    }

    [Fact]
    public void WhenTheProviderRequiresAModelAndHasNone_ThenTheModelIsRequired()
    {
        // Act
        var text = AgentModelHelpText.Format(new FakeProvider { RequiresModel = true }, providerTitle: "OpenAI");
        var isMissing = AgentModelHelpText.IsModelMissing(new FakeProvider { RequiresModel = true }, model: null);

        // Assert
        Assert.Equal("Required: OpenAI has no default model.", text);
        Assert.True(isMissing);
    }

    [Fact]
    public void WhenTheProviderRequiresAModelAndHasADefault_ThenTheModelIsNotRequired()
    {
        // Act
        var isMissing = AgentModelHelpText.IsModelMissing(new FakeProvider { RequiresModel = true, Model = "gpt-5" }, model: null);

        // Assert
        Assert.False(isMissing);
    }

    [Fact]
    public void WhenTheProviderRequiresAModelAndTheAgentSetsOne_ThenTheModelIsNotMissing()
    {
        // Act
        var isMissing = AgentModelHelpText.IsModelMissing(new FakeProvider { RequiresModel = true }, model: "gpt-5");

        // Assert
        Assert.False(isMissing);
    }

    [Fact]
    public void WhenTheProviderNeedsNoModel_ThenTheProviderDefaultIsUsed()
    {
        // Act
        var text = AgentModelHelpText.Format(new FakeProvider { RequiresModel = false }, providerTitle: "Claude CLI");

        // Assert
        Assert.Equal("Empty: the default of Claude CLI.", text);
    }

    [Fact]
    public void WhenNoProviderIsSelected_ThenTheModelIsNotRequired()
    {
        // Act
        var text = AgentModelHelpText.Format(provider: null, providerTitle: null);
        var isMissing = AgentModelHelpText.IsModelMissing(provider: null, model: null);

        // Assert
        Assert.Equal("Select a provider first.", text);
        Assert.False(isMissing);
    }
}
