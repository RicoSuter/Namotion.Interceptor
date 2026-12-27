using HomeBlaze.Services.DataDirectories;
using HomeBlaze.Services.Lifecycle;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.Tests.DataDirectories;

public class SubjectDataDirectoriesHandlerOrderTests
{
    [Fact]
    public void WhenTheSubjectDataFoldersAreAddedToTheApplicationContext_ThenTheHandlersRunInTheOrderTheyRelyOn()
    {
        // Arrange
        var context = SubjectContextFactory.Create(new ServiceCollection());
        var dataDirectories = new SubjectDataDirectories(
            Path.GetTempPath(),
            _ => new TaskCompletionSource<IInterceptorSubject>().Task,
            _ => null,
            (_, _) => Task.CompletedTask,
            TimeProvider.System,
            NullLogger<SubjectDataDirectories>.Instance);

        // Act
        context.AddService(dataDirectories);
        var handlers = context.GetServices<ILifecycleHandler>().ToList();

        // Assert
        var registry = handlers.FindIndex(handler => handler is SubjectRegistry);
        var subjectDataDirectories = handlers.FindIndex(handler => handler is SubjectDataDirectories);
        var contextInheritance = handlers.FindIndex(handler => handler is ContextInheritanceHandler);
        var methodProperties = handlers.FindIndex(handler => handler is MethodPropertyInitializer);
        var hosting = handlers.FindIndex(handler => handler is IHostedService);
        Assert.True(registry >= 0 && registry < subjectDataDirectories);
        Assert.True(subjectDataDirectories < contextInheritance);
        Assert.True(contextInheritance < methodProperties);
        Assert.True(contextInheritance < hosting);
    }
}
