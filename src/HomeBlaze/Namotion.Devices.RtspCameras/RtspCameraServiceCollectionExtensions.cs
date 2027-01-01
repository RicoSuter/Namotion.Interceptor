using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;

namespace Namotion.Devices.RtspCameras;

/// <summary>Registers cameras with dependency injection.</summary>
public static class RtspCameraServiceCollectionExtensions
{
    /// <summary>
    /// Adds an <see cref="RtspCamera"/> as a hosted subject, for a plain .NET host without HomeBlaze, as
    /// <see cref="HostedSubjectServiceCollectionExtensions.AddHostedSubject{T}"/> does.
    /// </summary>
    public static IServiceCollection AddRtspCamera(
        this IServiceCollection services,
        Action<RtspCamera>? configure = null,
        Func<IServiceProvider, IInterceptorSubjectContext?>? contextResolver = null)
        => services.AddHostedSubject(configure, contextResolver);
}
