using HomeBlaze.Abstractions;
using HomeBlaze.AI.Agents;
using HomeBlaze.AI.Mcp;
using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Paths;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.AI.ClaudeCli.Tests;

public class ClaudeCliProviderSettingsTests
{
    [Fact]
    public void WhenTheProviderIsInTheGraph_ThenTheCliPathIsAConfigurationPropertyHiddenFromMcp()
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
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Cli"] = new ClaudeCliProvider() };
        var pathProvider = new StateAttributePathProvider();
        var registeredRoot = root.TryGetRegisteredSubject()!;

        // Act
        var cliPath = registeredRoot.Properties.Single(property => property.Name == nameof(AgentTestRoot.Children))
            .Children.Single().Subject.TryGetRegisteredSubject()!.Properties.Single(property => property.Name == nameof(ClaudeCliProvider.CliPath));

        // Assert
        Assert.NotNull(cliPath.TryGetAttribute(KnownAttributes.Configuration));
        Assert.False(pathProvider.IsPropertyIncluded(cliPath));
        Assert.Null(pathProvider.TryGetPropertyFromPath(registeredRoot, "/Cli/CliPath"));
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
        root.Children = new Dictionary<string, IInterceptorSubject> { ["Cli"] = new ClaudeCliProvider() };

        // Act
        var stateProperties = root.Children["Cli"].TryGetRegisteredSubject()!.Properties
            .Where(property => property.TryGetAttribute(KnownAttributes.State) is not null)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        // Assert
        string[] expected =
        [
            nameof(ClaudeCliProvider.ActiveAgentCount),
            nameof(ClaudeCliProvider.FallbackModel),
            nameof(ClaudeCliProvider.InputTokenCount),
            nameof(ClaudeCliProvider.Model),
            nameof(ClaudeCliProvider.OutputTokenCount)
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), stateProperties);
        Assert.DoesNotContain(stateProperties, name => name is nameof(ClaudeCliProvider.CliPath));
    }
}
