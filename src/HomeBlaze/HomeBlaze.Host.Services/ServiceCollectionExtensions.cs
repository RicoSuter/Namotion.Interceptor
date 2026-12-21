using HomeBlaze.Host.Services.Display;
using HomeBlaze.Host.Services.Navigation;
using HomeBlaze.Services;
using HomeBlaze.Services.Components;
using HomeBlaze.Services.Discovery;
using HomeBlaze.Services.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HomeBlaze.Host.Services;

/// <summary>
/// Extension methods for registering HomeBlaze.Host.Services in dependency injection.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds HomeBlaze host services to the service collection.
    /// This includes component registry, navigation, and display services.
    /// Also calls AddHomeBlazeServices() to include base services.
    /// </summary>
    public static IServiceCollection AddHomeBlazeHostServices(this IServiceCollection services)
    {
        // Include base services
        services.AddHomeBlazeServices();

        // UI-specific services
        services.AddSingleton<SubjectComponentRegistry>();
        services.TryAddSingleton(TimeProvider.System);
        // The registry needs the component registry above, which only the host registers.
        services.AddSingleton<SubjectDiscoveryRegistry>();
        services.AddSingleton<SubjectDiscoveryService>();
        services.AddSingleton<NavigationItemResolver>();
        services.TryAddSingleton<NavigationTreeOptions>();
        services.AddSingleton<NavigationTreeService>();
        services.AddSingleton<MetadataLinkResolver>();
        services.AddScoped<PropertyRowLayoutService>();

        return services;
    }
}
