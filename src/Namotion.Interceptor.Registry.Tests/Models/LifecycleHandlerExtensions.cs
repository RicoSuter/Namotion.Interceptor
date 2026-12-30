using Namotion.Interceptor.Tracking.Lifecycle;

namespace Namotion.Interceptor.Registry.Tests.Models;

public static class LifecycleHandlerExtensions
{
    /// <summary>
    /// Runs the action whenever the subject enters the graph, before or after its own children attach.
    /// </summary>
    public static void OnAttach(
        this IInterceptorSubjectContext context, IInterceptorSubject subject, bool isAfterInheritance, Action action)
    {
        void Handle(SubjectLifecycleChange change)
        {
            if (change.IsContextAttach && ReferenceEquals(change.Subject, subject))
            {
                action();
            }
        }

        context.AddService<ILifecycleHandler>(isAfterInheritance
            ? new AfterInheritanceHandler(Handle)
            : new BeforeInheritanceHandler(Handle));
    }
}
