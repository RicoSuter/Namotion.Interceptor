using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.DataDirectories;

/// <summary>
/// Waits until the graph of a <see cref="RootManager"/> has settled after the start.
/// </summary>
internal static class GraphSettling
{
    /// <summary>
    /// Completes once the root is loaded and every <see cref="IStorageContainer"/> reachable from it has completed its
    /// <see cref="IStorageContainer.InitialLoad"/>, including containers that appear during the initial load of another.
    /// A container that leaves the graph is no longer awaited. Faults with the load exception when the root fails to load.
    /// </summary>
    /// <param name="rootManager">The root manager whose graph is awaited.</param>
    /// <param name="storageLeftGraph">Returns a task that completes when a storage container leaves the graph after the call.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task WaitAsync(RootManager rootManager, Func<Task> storageLeftGraph, CancellationToken cancellationToken)
    {
        var root = await rootManager.RootLoaded.WaitAsync(cancellationToken).ConfigureAwait(false);

        var pendingLoads = new List<Task>();
        while (true)
        {
            // Taken before the containers are collected, so a container that leaves during the collection wakes the wait.
            var storageLeft = storageLeftGraph();

            pendingLoads.Clear();
            CollectPendingLoads(root, pendingLoads);
            if (pendingLoads.Count == 0)
            {
                return;
            }

            await Task.WhenAny(Task.WhenAll(pendingLoads), storageLeft).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static void CollectPendingLoads(IInterceptorSubject root, List<Task> pendingLoads)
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

            if (subject is IStorageContainer container && container.InitialLoad is { IsCompleted: false } initialLoad)
            {
                pendingLoads.Add(initialLoad);
            }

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
