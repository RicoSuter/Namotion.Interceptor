using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Messaging;
using HomeBlaze.Services.DataDirectories;
using HomeBlaze.Services.Lifecycle;
using HomeBlaze.Services.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.DataDirectories;

public class SubjectDataDirectoriesHandlerOrderTests
{
    [Fact]
    public void WhenTheRootManagerAddsTheSubjectDataFolders_ThenTheOtherHandlersKeepTheirOrder()
    {
        // Arrange
        using var serviceProvider = CreateApplicationServices();
        var context = serviceProvider.GetRequiredService<IInterceptorSubjectContext>();

        // As a library that adds a handler without an order to the application context before the root manager exists.
        context.AddService(new UnorderedLifecycleHandler());

        // The same context with the other lifecycle handlers that the root manager adds, in its order.
        var contextWithoutDataFolders = SubjectContextFactory.Create(new ServiceCollection());
        contextWithoutDataFolders.AddService(new UnorderedLifecycleHandler());
        contextWithoutDataFolders.AddService<ISubjectPathResolver>(new SubjectPathResolver(contextWithoutDataFolders, () => null));
        contextWithoutDataFolders.AddService<IEventBus>(new EventBus());

        // Act
        _ = serviceProvider.GetRequiredService<RootManager>();
        var handlers = context.GetServices<ILifecycleHandler>()
            .Where(handler => handler is not SubjectDataDirectories)
            .Select(handler => handler.GetType().FullName)
            .ToList();

        // Assert
        var handlersWithoutDataFolders = contextWithoutDataFolders.GetServices<ILifecycleHandler>()
            .Select(handler => handler.GetType().FullName)
            .ToList();
        Assert.Equal(handlersWithoutDataFolders, handlers);
    }

    [Fact]
    public void WhenTheRootManagerAddsTheSubjectDataFolders_ThenTheHandlersRunInTheOrderTheyRelyOn()
    {
        // Arrange
        using var serviceProvider = CreateApplicationServices();
        var context = serviceProvider.GetRequiredService<IInterceptorSubjectContext>();

        // Act
        _ = serviceProvider.GetRequiredService<RootManager>();
        var handlers = context.GetServices<ILifecycleHandler>().ToList();

        // Assert
        var registry = handlers.FindIndex(handler => handler is SubjectRegistry);
        var subjectDataDirectories = handlers.FindIndex(handler => handler is SubjectDataDirectories);
        var contextInheritance = handlers.FindIndex(handler => handler is ContextInheritanceHandler);
        var methodProperties = handlers.FindIndex(handler => handler is MethodPropertyInitializer);
        var hosting = handlers.FindIndex(handler => handler is IHostedService);
        Assert.True(registry >= 0 && registry < subjectDataDirectories);
        Assert.True(contextInheritance < methodProperties);
        Assert.True(contextInheritance < hosting);
    }

    private static ServiceProvider CreateApplicationServices()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddHomeBlazeServices();
        return services.BuildServiceProvider();
    }

    private sealed class UnorderedLifecycleHandler : ILifecycleHandler
    {
        public void HandleLifecycleChange(SubjectLifecycleChange change)
        {
        }
    }
}
