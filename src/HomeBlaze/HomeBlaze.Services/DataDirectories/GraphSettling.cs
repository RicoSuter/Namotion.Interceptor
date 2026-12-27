using HomeBlaze.Abstractions;
using HomeBlaze.Storage.Abstractions;
using Namotion.Interceptor;

namespace HomeBlaze.Services.DataDirectories;

/// <summary>
/// Waits until the graph of a <see cref="RootManager"/> has settled after the start.
/// </summary>
internal static class GraphSettling
{
    /// <summary>
    /// Completes with the root once it is loaded and every <see cref="IStorageContainer"/> reachable from it has completed its
    /// <see cref="IStorageContainer.InitialLoad"/>, including containers that appear during the initial load of another.
    /// A container that leaves the graph is no longer awaited. Faults with the load exception when the root fails to load.
    /// </summary>
    /// <param name="rootManager">The root manager whose graph is awaited.</param>
    /// <param name="storageLeftGraph">Returns a task that completes when a storage container leaves the graph after the call.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public static async Task<IInterceptorSubject> WaitAsync(RootManager rootManager, Func<Task> storageLeftGraph, CancellationToken cancellationToken)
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
                return root;
            }

            await Task.WhenAny(Task.WhenAll(pendingLoads), storageLeft).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Names what <see cref="WaitAsync"/> still waits for: the root configuration until it is loaded, then the canonical
    /// path of every reachable <see cref="IStorageContainer"/> whose initial load is pending.
    /// </summary>
    /// <param name="rootManager">The root manager whose graph is awaited.</param>
    public static IReadOnlyList<string> DescribePendingLoads(RootManager rootManager)
    {
        if (!rootManager.RootLoaded.IsCompletedSuccessfully)
        {
            return ["the root configuration"];
        }

        var root = rootManager.RootLoaded.Result;
        var pathResolver = root.Context.TryGetService<ISubjectPathResolver>();
        var pending = new List<string>();
        foreach (var subject in SubjectGraph.EnumerateReachable(root))
        {
            if (subject is IStorageContainer { InitialLoad.IsCompleted: false })
            {
                pending.Add(pathResolver?.GetPath(subject, PathStyle.Canonical) ?? subject.GetType().Name);
            }
        }

        return pending;
    }

    private static void CollectPendingLoads(IInterceptorSubject root, List<Task> pendingLoads)
    {
        foreach (var subject in SubjectGraph.EnumerateReachable(root))
        {
            if (subject is IStorageContainer container && container.InitialLoad is { IsCompleted: false } initialLoad)
            {
                pendingLoads.Add(initialLoad);
            }
        }
    }
}
