using System.Reflection;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.AI.Anthropic.Tests;

public class AnthropicProviderSettingsTests
{
    [Fact]
    public void WhenTheProviderIsInTheGraph_ThenTheApiKeyIsAConfigurationPropertyHiddenFromMcp()
    {
        // Arrange
        var root = AgentTestContext.CreateRoot("Api", new AnthropicProvider());
        var pathProvider = new StateAttributePathProvider();
        var registeredRoot = root.TryGetRegisteredSubject()!;

        // Act
        var apiKey = registeredRoot.Properties.Single(property => property.Name == nameof(AgentTestRoot.Children))
            .Children.Single().Subject.TryGetRegisteredSubject()!.Properties.Single(property => property.Name == nameof(AnthropicProvider.ApiKey));

        // Assert
        Assert.NotNull(apiKey.TryGetAttribute(KnownAttributes.Configuration));
        Assert.True(typeof(AnthropicProvider).GetProperty(nameof(AnthropicProvider.ApiKey))!.GetCustomAttribute<ConfigurationAttribute>()?.IsSecret);
        Assert.False(pathProvider.IsPropertyIncluded(apiKey));
        Assert.Null(pathProvider.TryGetPropertyFromPath(registeredRoot, "/Api/ApiKey"));
    }

    [Fact]
    public void WhenTheProviderIsInTheGraph_ThenOnlyItsNonSecretSettingsAndCountersAreState()
    {
        // Arrange
        var root = AgentTestContext.CreateRoot("Api", new AnthropicProvider());

        // Act
        var stateProperties = root.Children["Api"].TryGetRegisteredSubject()!.Properties
            .Where(property => property.TryGetAttribute(KnownAttributes.State) is not null)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Assert
        string[] expected =
        [
            nameof(AnthropicProvider.ActiveAgentCount),
            nameof(AnthropicProvider.HistoryTokenBudget),
            nameof(AnthropicProvider.InputTokenCount),
            nameof(AnthropicProvider.MaxTokens),
            nameof(AnthropicProvider.Model),
            nameof(AnthropicProvider.OutputTokenCount)
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), stateProperties);
    }
}
