using System.Reflection;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.AI.OpenAi.Tests;

public class OpenAiProviderSettingsTests
{
    [Fact]
    public void WhenTheProviderIsInTheGraph_ThenTheApiKeyIsAConfigurationPropertyHiddenFromMcp()
    {
        // Arrange
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var root = new AgentTestRoot(context);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["OpenAi"] = new OpenAiProvider() };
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
        var context = InterceptorSubjectContext.Create()
            .WithFullPropertyTracking()
            .WithRegistry()
            .WithLifecycle()
            .WithService<IPropertyLifecycleHandler>(
                () => new PropertyAttributeInitializer(),
                handler => handler is PropertyAttributeInitializer);
        var root = new AgentTestRoot(context);
        root.Children = new Dictionary<string, IInterceptorSubject> { ["OpenAi"] = new OpenAiProvider() };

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
        Assert.DoesNotContain(stateProperties, name => name is nameof(OpenAiProvider.ApiKey) or nameof(OpenAiProvider.Endpoint));
    }
}
