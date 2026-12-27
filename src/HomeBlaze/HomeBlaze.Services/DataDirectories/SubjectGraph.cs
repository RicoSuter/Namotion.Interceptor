using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.DataDirectories;

/// <summary>
/// Walks the subjects of a graph through the registry.
/// </summary>
internal static class SubjectGraph
{
    /// <summary>
    /// Enumerates the root and every subject reachable from it through the children of registered properties, each once.
    /// </summary>
    /// <param name="root">The subject to start from.</param>
    public static IEnumerable<IInterceptorSubject> EnumerateReachable(IInterceptorSubject root)
    {
        var visited = new HashSet<IInterceptorSubject>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<IInterceptorSubject>();
        pending.Push(root);

        while (pending.TryPop(out var subject))
        {
            if (!visited.Add(subject))
            {
                continue;
            }

            yield return subject;

            if (subject.TryGetRegisteredSubject() is not { } registeredSubject)
            {
                continue;
            }

            foreach (var property in registeredSubject.Properties)
            {
                if (property.CanContainSubjects)
                {
                    foreach (var child in property.Children)
                    {
                        pending.Push(child.Subject);
                    }
                }
            }
        }
    }
}
