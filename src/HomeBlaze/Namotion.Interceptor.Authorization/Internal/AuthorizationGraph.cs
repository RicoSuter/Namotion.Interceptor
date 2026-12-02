using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>Tests registration identity and the host-supplied root in the registry whose version validates this walk.</summary>
internal readonly struct AuthorizationGraph(ISubjectRegistry registry, IInterceptorSubject root)
{
    public static bool TryCreate(RegisteredSubject subject, IInterceptorSubject? root, out AuthorizationGraph graph)
    {
        if (root is not null && subject.Subject.Context.TryGetService<ISubjectRegistry>() is { } registry)
        {
            graph = new AuthorizationGraph(registry, root);
            return true;
        }

        graph = default;
        return false;
    }

    public ConsistentRead BeginRead() => new(registry);

    public bool IsCurrent(RegisteredSubject subject)
        => ReferenceEquals(registry.TryGetRegisteredSubject(subject.Subject), subject);

    public bool IsTrustedRoot(IInterceptorSubject subject) => ReferenceEquals(root, subject);
}
