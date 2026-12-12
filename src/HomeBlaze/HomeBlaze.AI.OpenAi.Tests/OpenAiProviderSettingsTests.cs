using System.Reflection;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Authorization;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.AI.OpenAi.Tests;

public class OpenAiProviderSettingsTests
{
    [Fact]
    public void WhenTheProviderIsInTheGraph_ThenTheApiKeyIsAConfigurationPropertyHiddenFromMcp()
    {
        // Arrange
        var root = AgentTestContext.CreateRoot("OpenAi", new OpenAiProvider());
        var pathProvider = new StateAttributePathProvider();
        var registeredRoot = root.TryGetRegisteredSubject()!;

        // Act
        var apiKey = registeredRoot.Properties.Single(property => property.Name == nameof(AgentTestRoot.Children))
            .Children.Single().Subject.TryGetRegisteredSubject()!.Properties.Single(property => property.Name == nameof(OpenAiProvider.ApiKey));

        var endpoint = apiKey.Parent.Properties.Single(property => property.Name == nameof(OpenAiProvider.Endpoint));

        // Assert
        Assert.NotNull(endpoint.TryGetAttribute(KnownAttributes.Configuration));
        Assert.NotNull(apiKey.TryGetAttribute(KnownAttributes.Configuration));
        Assert.True(typeof(OpenAiProvider).GetProperty(nameof(OpenAiProvider.ApiKey))!.GetCustomAttribute<ConfigurationAttribute>()?.IsSecret);
        Assert.False(pathProvider.IsPropertyIncluded(apiKey));
        Assert.Null(pathProvider.TryGetPropertyFromPath(registeredRoot, "/OpenAi/ApiKey"));
    }

    [Fact]
    public void WhenTheProviderIsInTheGraph_ThenOnlyItsNonSecretSettingsAndCountersAreState()
    {
        // Arrange
        var root = AgentTestContext.CreateRoot("OpenAi", new OpenAiProvider());

        // Act
        var stateProperties = root.Children["OpenAi"].TryGetRegisteredSubject()!.Properties
            .Where(property => property.TryGetAttribute(KnownAttributes.State) is not null)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Assert
        string[] expected =
        [
            nameof(OpenAiProvider.ActiveAgentCount),
            nameof(OpenAiProvider.Api),
            nameof(OpenAiProvider.HistoryTokenBudget),
            nameof(OpenAiProvider.InputTokenCount),
            nameof(OpenAiProvider.MaxTokens),
            nameof(OpenAiProvider.Model),
            nameof(OpenAiProvider.OutputTokenCount)
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), stateProperties);
    }
}
