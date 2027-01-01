using HomeBlaze.Services.Lifecycle;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking;
using Namotion.Interceptor.Tracking.Lifecycle;
using Namotion.Interceptor.Tracking.Parent;

namespace HomeBlaze.Cameras.Components.Tests;

/// <summary>Registers subjects with their operations as the application does, without which a viewer may see and do nothing.</summary>
internal static class TestSubjects
{
    public static IInterceptorSubjectContext CreateContext() =>
        InterceptorSubjectContext.Create().WithFullPropertyTracking().WithRegistry().WithParents().WithLifecycle()
            .WithService<ILifecycleHandler>(() => new MethodPropertyInitializer(), handler => handler is MethodPropertyInitializer);

    /// <summary>Registers the source, unless it is registered already, and returns it.</summary>
    public static TSource Register<TSource>(TSource source)
        where TSource : class
    {
        if (source is IInterceptorSubject subject && subject.TryGetRegisteredSubject() is null)
        {
            subject.Context.AddFallbackContext(CreateContext());
        }

        return source;
    }

    /// <summary>Gets a member of a registered subject.</summary>
    public static RegisteredSubjectProperty GetMember(IInterceptorSubject subject, string name) =>
        subject.TryGetRegisteredSubject()!.TryGetProperty(name)!;
}
