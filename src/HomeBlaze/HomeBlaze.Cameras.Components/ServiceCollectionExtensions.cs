using HomeBlaze.Cameras.Abstractions;
using HomeBlaze.Cameras.Components.FullScreen;
using Microsoft.Extensions.DependencyInjection;

namespace HomeBlaze.Cameras.Components;

/// <summary>
/// Extension methods for registering the HomeBlaze camera UI in dependency injection.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds the <see cref="ICameraViewer"/> through which tiles and cameras open the full screen dialog.
    /// </summary>
    public static IServiceCollection AddCameraViewer(this IServiceCollection services)
    {
        // Scoped, because the dialog service belongs to the circuit.
        services.AddScoped<ICameraViewer, CameraViewer>();
        return services;
    }
}
