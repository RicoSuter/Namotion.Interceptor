using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Paths;
using Xunit;

namespace HomeBlaze.Authorization.Tests;

public class AuthorizationServiceCollectionExtensionsTests
{
    [Fact]
    public void WhenAddedTwice_ThenOneServiceResolvesOverTheRegisteredContextAndRootManager()
    {
        // Arrange
        var context = TestContext.Create();
        var services = new ServiceCollection();
        services.AddSingleton(context);
        services.AddSingleton(CreateRootManager(context));

        // Act
        services.AddHomeBlazeAuthorization(new DefaultPathProvider('/'));
        services.AddHomeBlazeAuthorization(new DefaultPathProvider('/'));
        using var serviceProvider = services.BuildServiceProvider();
        var service = serviceProvider.GetRequiredService<AuthorizationService>();

        // Assert
        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(AuthorizationService));
        Assert.Equal(AuthorizationService.GraphNotLoadedError, service.GetPolicy([BuiltInRoles.ReaderName]).Error);
    }

    // Not started, so its root is not loaded.
    private static RootManager CreateRootManager(IInterceptorSubjectContext context)
    {
        var typeProvider = new TypeProvider();
        RootManager? rootManager = null;
        var pathResolver = new SubjectPathResolver(context, () => rootManager?.Root);
        rootManager = new RootManager(
            new SubjectTypeRegistry(typeProvider),
            new ConfigurableSubjectSerializer(typeProvider, new ServiceCollection().BuildServiceProvider()),
            context,
            pathResolver);
        return rootManager;
    }
}
