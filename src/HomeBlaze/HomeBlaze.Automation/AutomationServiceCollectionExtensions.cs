using HomeBlaze.Authorization;
using HomeBlaze.Automation.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HomeBlaze.Automation;

/// <summary>Registers the services of automations.</summary>
public static class AutomationServiceCollectionExtensions
{
    /// <summary>
    /// Adds the services that automations take, apart from the <see cref="AuthorizationService"/>, which
    /// <see cref="HomeBlaze.Authorization.AuthorizationServiceCollectionExtensions.AddHomeBlazeAuthorization"/> registers.
    /// </summary>
    public static IServiceCollection AddHomeBlazeAutomation(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AutomationChangeDispatcher>();
        return services;
    }
}
