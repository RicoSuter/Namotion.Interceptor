using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;

namespace Namotion.Devices.Matter;

public static class MatterServiceCollectionExtensions
{
    /// <summary>Adds a <see cref="MatterController"/> as a hosted subject.</summary>
    public static IServiceCollection AddMatter(
        this IServiceCollection services,
        Action<MatterController>? configure = null,
        Func<IServiceProvider, IInterceptorSubjectContext?>? contextResolver = null)
        => services.AddHostedSubject(configure, contextResolver);
}
