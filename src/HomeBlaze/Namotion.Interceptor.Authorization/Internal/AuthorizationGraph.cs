using Namotion.Interceptor.Registry.Abstractions;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>
/// The registry whose structure version validates an evaluation, and the configured root. An evaluation checks with
/// <see cref="IsCurrent"/> only the registration it starts from: the registry unlinks a subject from the parents of its
/// children before it unregisters it, so in a read the version validates, every subject reached through the parents of
/// a current registration is current too (see Parents and children in the registry documentation).
/// </summary>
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

    /// <summary>Whether the registry holds the subject through this instance; takes the registry's lock.</summary>
    public bool IsCurrent(RegisteredSubject subject)
        => ReferenceEquals(registry.TryGetRegisteredSubject(subject.Subject), subject);

    public bool IsConfiguredRoot(IInterceptorSubject subject) => ReferenceEquals(root, subject);
}
