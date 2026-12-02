using HomeBlaze.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry.Paths;

namespace HomeBlaze.Authorization;

/// <summary>
/// Registers the HomeBlaze authorization services.
/// </summary>
public static class AuthorizationServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="AuthorizationService"/> as a singleton over the registered <see cref="IInterceptorSubjectContext"/>,
    /// with the root of the graph from the registered <see cref="RootManager"/>. A second call has no effect.
    /// </summary>
    /// <param name="services">The services.</param>
    /// <param name="pathProvider">
    /// The path provider of the tools that show the graph to the principals, which rule paths are matched against,
    /// see <see cref="AuthorizationService(IInterceptorSubjectContext, PathProviderBase, Func{IInterceptorSubject}, ILogger{AuthorizationService})"/>.
    /// </param>
    public static IServiceCollection AddHomeBlazeAuthorization(this IServiceCollection services, PathProviderBase pathProvider)
    {
        ArgumentNullException.ThrowIfNull(pathProvider);

        services.TryAddSingleton(serviceProvider =>
        {
            // Resolved on first use, by the background update that the constructor queues, and only once, because the
            // provider is called on every policy request.
            var rootManager = new Lazy<RootManager>(serviceProvider.GetRequiredService<RootManager>);
            return new AuthorizationService(
                serviceProvider.GetRequiredService<IInterceptorSubjectContext>(),
                pathProvider,
                () => rootManager.Value.Root,
                serviceProvider.GetService<ILogger<AuthorizationService>>());
        });
        return services;
    }
}
