using HomeBlaze.Authorization;
using HomeBlaze.Automation.Runtime;
using HomeBlaze.Automation.Tests.Testing;
using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Automation.Tests;

public class AutomationServiceCollectionExtensionsTests
{
    private static ServiceCollection CreateServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null));
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton(new TestGraph().Context);
        return services;
    }

    [Fact]
    public void WhenAutomationIsAdded_ThenAnAutomationCanBeCreatedFromTheServicesWithTheirAuthorization()
    {
        // Arrange
        var services = CreateServices();
        // No RootManager is registered, so the service gets no root, as it would before the graph is loaded.
        services.AddSingleton(serviceProvider => new AuthorizationService(
            serviceProvider.GetRequiredService<IInterceptorSubjectContext>(), new DefaultPathProvider('/'), () => null));

        // Act
        services.AddHomeBlazeAutomation();
        using var provider = services.BuildServiceProvider();
        using var automation = ActivatorUtilities.CreateInstance<Automation>(provider);

        // Assert
        Assert.Same(provider.GetRequiredService<AuthorizationService>(), automation.AuthorizationService);
        Assert.Same(TimeProvider.System, automation.TimeProvider);
        Assert.True(automation.Enabled);
        Assert.Empty(automation.Roles);
    }

    [Fact]
    public void WhenAutomationIsAdded_ThenEveryAutomationUsesTheRegisteredChangeDispatcher()
    {
        // Arrange
        var services = CreateServices();
        services.AddSingleton(TestAuthorization.Shared);
        services.AddHomeBlazeAutomation();
        using var provider = services.BuildServiceProvider();

        // Act
        using var first = ActivatorUtilities.CreateInstance<Automation>(provider);
        using var second = ActivatorUtilities.CreateInstance<Automation>(provider);

        // Assert
        Assert.Same(provider.GetRequiredService<AutomationChangeDispatcher>(), first.ChangeDispatcher);
        Assert.Same(first.ChangeDispatcher, second.ChangeDispatcher);
    }

    [Fact]
    public void WhenNoChangeDispatcherIsRegistered_ThenTheAutomationUsesTheSharedOne()
    {
        // Arrange
        using var provider = new ServiceCollection().BuildServiceProvider();

        // Act
        using var automation = new Automation(
            new SubjectPathResolver(InterceptorSubjectContext.Create(), () => null), TimeProvider.System, TestAuthorization.Shared, provider, NullLogger<Automation>.Instance);

        // Assert
        Assert.Same(AutomationChangeDispatcher.From(provider), automation.ChangeDispatcher);
    }

    [Fact]
    public void WhenAuthorizationIsNotRegistered_ThenCreatingAnAutomationThrowsInsteadOfAllowingAll()
    {
        // Arrange
        var services = CreateServices();
        services.AddHomeBlazeAutomation();
        using var provider = services.BuildServiceProvider();

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() => ActivatorUtilities.CreateInstance<Automation>(provider));
    }
}
