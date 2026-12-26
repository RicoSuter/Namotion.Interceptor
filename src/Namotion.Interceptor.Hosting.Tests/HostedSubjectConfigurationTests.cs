using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Hosting.Tests.Models;
using Namotion.Interceptor.Testing;

namespace Namotion.Interceptor.Hosting.Tests;

public class HostedSubjectConfigurationTests
{
    [Fact]
    public async Task WhenHostedSubjectHasAConfigurationCallback_ThenItsServiceStartsAfterConfiguration()
    {
        // Arrange
        var services = new ServiceCollection().AddLogging();
        var context = InterceptorSubjectContext.Create().WithHostedServices(services);
        var handler = Assert.Single(context.GetServices<IHostedService>());
        services.AddSingleton(context);
        services.AddSubject<ConfiguredHostedSubject>(subject =>
        {
            handler.StartAsync(CancellationToken.None).GetAwaiter().GetResult();
            subject.Configuration = "configured";
        }, contextResolver: serviceProvider => serviceProvider.GetRequiredService<IInterceptorSubjectContext>());
        await using var provider = services.BuildServiceProvider();

        try
        {
            // Act
            var subject = provider.GetRequiredService<ConfiguredHostedSubject>();

            // Assert
            Assert.Equal("configured", await subject.Started.Task.WaitAsync(TestTimeouts.Default));
        }
        finally
        {
            await handler.StopAsync(CancellationToken.None);
        }
    }
}
