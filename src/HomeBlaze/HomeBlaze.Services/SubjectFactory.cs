using Microsoft.Extensions.DependencyInjection;
using Namotion.Interceptor;
using Namotion.Interceptor.Hosting;

namespace HomeBlaze.Services;

/// <summary>
/// Factory for creating subject instances using dependency injection.
/// </summary>
public class SubjectFactory
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ConfigurableSubjectSerializer _serializer;

    public SubjectFactory(IServiceProvider serviceProvider, ConfigurableSubjectSerializer serializer)
    {
        _serviceProvider = serviceProvider;
        _serializer = serializer;
    }

    /// <summary>
    /// Creates a new instance of the specified subject type. Its hosted service is not activated, see
    /// <see cref="ActivateHostedService"/>.
    /// </summary>
    /// <remarks>
    /// A type with a generated context constructor is attached to the root context right away: it is known to the
    /// registry and, when it is a hosted service, starts. Pass a subject that is not handed over to a parent to
    /// <see cref="DiscardSubject"/>.
    /// </remarks>
    public IInterceptorSubject CreateSubject(Type type)
    {
        var instance = ActivatorUtilities.CreateInstance(_serviceProvider, type);
        if (instance is IInterceptorSubject subject)
        {
            return subject;
        }

        throw new InvalidOperationException(
            $"Type {type.FullName} must implement IInterceptorSubject.");
    }

    /// <summary>
    /// Creates a new instance of the specified subject type.
    /// </summary>
    public T CreateSubject<T>() where T : IInterceptorSubject
    {
        return (T)CreateSubject(typeof(T));
    }

    /// <summary>
    /// Activates the hosted service of a created subject with the application's service provider.
    /// </summary>
    /// <remarks>
    /// Call once the subject is configured and only when it is kept: a subject created with the
    /// application's context is already attached to it, so the service starts right away and keeps
    /// running until the subject is detached.
    /// </remarks>
    public IHostedServiceAttachment? ActivateHostedService(IInterceptorSubject subject)
    {
        return subject.ActivateHostedService(_serviceProvider);
    }

    /// <summary>
    /// Detaches a subject created by this factory that was never handed over to a parent: it leaves the registry
    /// and, when it is a hosted service, is stopped. It and the subjects in its configuration stop holding their secret keys. Does nothing for a subject that was created detached.
    /// </summary>
    public void DiscardSubject(IInterceptorSubject subject)
    {
        _serializer.ReleaseSecrets(subject);
        if (_serviceProvider.GetService<IInterceptorSubjectContext>() is { } rootContext)
        {
            subject.Context.RemoveFallbackContext(rootContext);
        }
    }
}
