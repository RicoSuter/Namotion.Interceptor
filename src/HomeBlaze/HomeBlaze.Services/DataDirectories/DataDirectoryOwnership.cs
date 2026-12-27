using HomeBlaze.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Registry;

namespace HomeBlaze.Services.DataDirectories;

/// <summary>
/// Gives each data folder id one owner instance at a time: a request waits until the previous owner is detached and its
/// hosted services have stopped, and the ids that several attached owners declared when the graph settled are refused.
/// </summary>
/// <remarks>
/// <see cref="Attached"/> and <see cref="Detached"/> must see every attach and detach of an owner, each after the registry.
/// </remarks>
internal sealed class DataDirectoryOwnership
{
    private static readonly TimeSpan WarningInterval = TimeSpan.FromSeconds(10);

    private readonly Func<IInterceptorSubject, CancellationToken, Task> _waitForHostedServicesStoppedAsync;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly CancellationToken _stoppingToken;

    // Guards the fields below. Nothing is awaited while it is held, and neither hosting nor a configuration writer is
    // called under it.
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Holder> _holders = new(StringComparer.Ordinal);
    private Dictionary<string, string>? _startupDuplicates;
    private IInterceptorSubject? _root;

    /// <summary>
    /// Creates the ownership of the data folders.
    /// </summary>
    /// <param name="waitForHostedServicesStoppedAsync">Completes once the hosted services of a detached subject have stopped.</param>
    /// <param name="timeProvider">The time provider for the warnings of long waits.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="stoppingToken">Cancels the releases in progress; nothing is released after it is cancelled.</param>
    public DataDirectoryOwnership(
        Func<IInterceptorSubject, CancellationToken, Task> waitForHostedServicesStoppedAsync,
        TimeProvider timeProvider,
        ILogger logger,
        CancellationToken stoppingToken)
    {
        _waitForHostedServicesStoppedAsync = waitForHostedServicesStoppedAsync;
        _timeProvider = timeProvider;
        _logger = logger;
        _stoppingToken = stoppingToken;
    }

    /// <summary>
    /// Records the settled graph: every id declared by more than one attached owner reachable from <paramref name="root"/>
    /// becomes a startup duplicate, which <see cref="AcquireAsync"/> refuses until the process restarts. Called once.
    /// </summary>
    /// <param name="root">The root of the settled graph.</param>
    public void Settle(IInterceptorSubject root)
    {
        var declarers = new Dictionary<string, List<IInterceptorSubject>>(StringComparer.Ordinal);
        foreach (var subject in SubjectGraph.EnumerateReachable(root))
        {
            if (subject is IDataDirectoryOwner { DataDirectoryId: { } id })
            {
                if (!declarers.TryGetValue(id, out var subjects))
                {
                    declarers[id] = subjects = [];
                }

                subjects.Add(subject);
            }
        }

        var duplicates = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, subjects) in declarers)
        {
            if (subjects.Count > 1)
            {
                duplicates[id] =
                    $"The data folder id '{id}' is declared by more than one subject: {string.Join(", ", subjects.Select(Describe))}. " +
                    "Remove dataDirectoryId from the copied file and restart.";
            }
        }

        lock (_lock)
        {
            _root = root;
            _startupDuplicates = duplicates;
        }
    }

    /// <summary>
    /// Makes <paramref name="owner"/> the owner of <paramref name="id"/>, waiting while another instance owns it and logging
    /// a warning every 10 seconds of the wait. Returns at once when <paramref name="owner"/> already owns it.
    /// </summary>
    /// <param name="owner">The requesting owner.</param>
    /// <param name="subject">The requesting owner as a subject.</param>
    /// <param name="id">The validated data folder id of the owner.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <exception cref="InvalidOperationException">The id is a startup duplicate.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled while waiting.</exception>
    public async Task AcquireAsync(IDataDirectoryOwner owner, IInterceptorSubject subject, string id, CancellationToken cancellationToken)
    {
        var description = Describe(subject);
        Holder? holder;
        int generation;
        while (true)
        {
            lock (_lock)
            {
                if (_startupDuplicates?.TryGetValue(id, out var message) == true)
                {
                    throw new InvalidOperationException(message);
                }

                if (!_holders.TryGetValue(id, out holder))
                {
                    holder = new Holder(owner, subject, id, description);
                    generation = holder.Generation;
                    _holders.Add(id, holder);
                    break;
                }

                // Also while the owner is detached: it holds the id until its stop has run, and a stop that asks for the
                // folder must not wait for its own release.
                if (ReferenceEquals(holder.Owner, owner))
                {
                    KeepIfAttached(holder, subject);
                    return;
                }
            }

            await WaitForReleaseAsync(holder, description, cancellationToken).ConfigureAwait(false);
        }

        // The detach of a subject that was detached while it waited ran before it held the folder, so it releases now.
        // The registry forgets a subject before this handler sees its detach, so either this check or Detached sees it;
        // an attach or detach seen since the insertion changed the generation and is handled by its own event.
        if (subject.TryGetRegisteredSubject() is null)
        {
            int releaseGeneration;
            lock (_lock)
            {
                if (holder.Generation != generation)
                {
                    return;
                }

                releaseGeneration = holder.MarkDetached();
            }

            _ = ReleaseAsync(holder, releaseGeneration);
        }
    }

    /// <summary>
    /// Returns whether <paramref name="owner"/> owns <paramref name="id"/>, and then keeps the id with an attached owner as
    /// <see cref="Attached"/> does. Does not wait and does not throw.
    /// </summary>
    /// <param name="owner">The requesting owner.</param>
    /// <param name="subject">The requesting owner as a subject.</param>
    /// <param name="id">The data folder id of the owner.</param>
    public bool TryKeep(IDataDirectoryOwner owner, IInterceptorSubject subject, string id)
    {
        lock (_lock)
        {
            if (!_holders.TryGetValue(id, out var holder) || !ReferenceEquals(holder.Owner, owner))
            {
                return false;
            }

            KeepIfAttached(holder, subject);
            return true;
        }
    }

    /// <summary>
    /// Keeps the ids that <paramref name="owner"/> holds with it: a release started by an earlier detach no longer hands
    /// them over. Does not throw.
    /// </summary>
    /// <param name="owner">The attached owner.</param>
    public void Attached(IDataDirectoryOwner owner)
    {
        lock (_lock)
        {
            foreach (var holder in _holders.Values)
            {
                if (ReferenceEquals(holder.Owner, owner))
                {
                    holder.MarkAttached();
                }
            }
        }
    }

    /// <summary>
    /// Starts releasing every id that <paramref name="owner"/> holds: once the hosted services it has now have stopped,
    /// or failed to stop, the id goes to the next request, unless the owner was attached or detached again meanwhile.
    /// Returns without waiting and does not throw.
    /// </summary>
    /// <param name="owner">The detached owner.</param>
    public void Detached(IDataDirectoryOwner owner)
    {
        List<(Holder Holder, int Generation)>? releases = null;
        lock (_lock)
        {
            foreach (var holder in _holders.Values)
            {
                if (ReferenceEquals(holder.Owner, owner))
                {
                    (releases ??= []).Add((holder, holder.MarkDetached()));
                }
            }
        }

        if (releases is not null)
        {
            // Started inline, so the wait covers the hosted services that the subject had when it was detached. Each
            // detach waits afresh: an earlier wait does not cover a restart and stop queued after it was taken.
            foreach (var (holder, generation) in releases)
            {
                _ = ReleaseAsync(holder, generation);
            }
        }
    }

    /// <summary>
    /// Gets whether the folder of <paramref name="owner"/> may be deleted: the graph has settled, its id is not a startup
    /// duplicate, and no attached owner other than <paramref name="owner"/> declares the id.
    /// </summary>
    /// <param name="owner">The owner whose folder would be deleted.</param>
    public bool IsDeletable(IDataDirectoryOwner owner)
    {
        if (owner.DataDirectoryId is not { } id)
        {
            return false;
        }

        IInterceptorSubject? root;
        lock (_lock)
        {
            if (_startupDuplicates is null || _startupDuplicates.ContainsKey(id))
            {
                return false;
            }

            root = _root;
        }

        foreach (var subject in SubjectGraph.EnumerateReachable(root!))
        {
            if (subject is IDataDirectoryOwner other && !ReferenceEquals(other, owner) && other.DataDirectoryId == id)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Completes once <paramref name="owner"/> holds no id: at once when it holds none, else when the release of each id it
    /// holds has handed the id over. Does not complete while an attach keeps an id with the owner.
    /// </summary>
    /// <param name="owner">The owner.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    public Task WaitUntilReleasedAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        List<Task>? releases = null;
        lock (_lock)
        {
            foreach (var holder in _holders.Values)
            {
                if (ReferenceEquals(holder.Owner, owner))
                {
                    (releases ??= []).Add(holder.Released.Task);
                }
            }
        }

        return releases is null ? Task.CompletedTask : Task.WhenAll(releases).WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Holds <paramref name="id"/> for deleting the folder of <paramref name="owner"/>, so that a request for the id waits
    /// until the returned reservation is disposed. Returns null when the folder must not be deleted: see
    /// <see cref="IsDeletable"/>, or another instance holds the id.
    /// </summary>
    /// <param name="owner">The deleted owner.</param>
    /// <param name="subject">The deleted owner as a subject.</param>
    /// <param name="id">The data folder id of the owner.</param>
    public IDisposable? TryReserveForDeletion(IDataDirectoryOwner owner, IInterceptorSubject subject, string id)
    {
        if (!IsDeletable(owner))
        {
            return null;
        }

        // Held by no owner, so that neither a request nor an attach or detach of the deleted owner ends the reservation.
        var holder = new Holder(DeletionOwner.Instance, subject, id, Describe(subject));
        lock (_lock)
        {
            // Taken by a request since the graph was walked, which then holds the folder.
            if (!_holders.TryAdd(id, holder))
            {
                return null;
            }
        }

        return new DeletionReservation(this, holder);
    }

    private void EndDeletion(Holder holder)
    {
        lock (_lock)
        {
            if (_holders.TryGetValue(holder.Id, out var current) && ReferenceEquals(current, holder))
            {
                _holders.Remove(holder.Id);
            }
        }

        holder.Released.TrySetResult();
    }

    // Under the lock. A request of an attached owner keeps its id as its attach does, since the hosted services that its
    // attach restarts can ask before Attached sees the attach. Read under the lock: the registry forgets a subject before
    // Detached sees its detach, so a detach that follows a positive read starts its own release.
    private static void KeepIfAttached(Holder holder, IInterceptorSubject subject)
    {
        if (subject.TryGetRegisteredSubject() is not null)
        {
            holder.MarkAttached();
        }
    }

    private static string Describe(IInterceptorSubject subject) =>
        subject.Context.TryGetService<ISubjectPathResolver>()?.GetPath(subject, PathStyle.Canonical) ??
        subject.GetType().FullName ?? subject.GetType().Name;

    private async Task WaitForReleaseAsync(Holder holder, string description, CancellationToken cancellationToken)
    {
        var released = holder.Released.Task;
        using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var delay = Task.Delay(WarningInterval, _timeProvider, delayCancellation.Token);
            while (true)
            {
                if (await Task.WhenAny(released, delay).ConfigureAwait(false) == released)
                {
                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();

                // Armed before the warning, so each interval starts where the previous one ended.
                delay = Task.Delay(WarningInterval, _timeProvider, delayCancellation.Token);

                var holderPath = holder.Subject.Context.TryGetService<ISubjectPathResolver>()?.GetPath(holder.Subject, PathStyle.Canonical) ?? holder.Description;
                _logger.LogWarning(
                    "{Subject} is waiting for {Holder} to release data folder {DataDirectoryId}; if this is a copied file, remove dataDirectoryId from it and restart.",
                    description, holderPath, holder.Id);
            }
        }
        finally
        {
            delayCancellation.Cancel();
        }
    }

    private async Task ReleaseAsync(Holder holder, int generation)
    {
        try
        {
            await _waitForHostedServicesStoppedAsync(holder.Subject, _stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stoppingToken.IsCancellationRequested)
        {
            // The host stops: the id stays held, so nothing is handed out or deleted any more.
            return;
        }
        catch (Exception exception)
        {
            // The hosting handler logs a failed stop; the subject no longer uses the folder either way.
            _logger.LogDebug(exception, "The hosted services of {Subject} failed to stop; releasing data folder {DataDirectoryId}.", holder.Description, holder.Id);
        }

        lock (_lock)
        {
            // Changed by a later attach, which keeps the id with the owner, or by a later detach, whose own release
            // hands it over.
            if (holder.Generation != generation)
            {
                return;
            }

            _holders.Remove(holder.Id);
        }

        holder.Released.TrySetResult();
    }

    private sealed class DeletionOwner : IDataDirectoryOwner
    {
        public static readonly DeletionOwner Instance = new();

        public string? DataDirectoryId
        {
            get => null;
            set => throw new NotSupportedException();
        }
    }

    private sealed class DeletionReservation(DataDirectoryOwnership ownership, Holder holder) : IDisposable
    {
        public void Dispose() => ownership.EndDeletion(holder);
    }

    private sealed class Holder(IDataDirectoryOwner owner, IInterceptorSubject subject, string id, string description)
    {
        public IDataDirectoryOwner Owner { get; } = owner;

        public IInterceptorSubject Subject { get; } = subject;

        public string Id { get; } = id;

        /// <summary>The path of the owner when it took the id, for the warnings once it has left the graph.</summary>
        public string Description { get; } = description;

        public TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Counts the attaches and detaches seen since the owner took the id. Guarded by the lock of the ownership.</summary>
        public int Generation { get; private set; }

        public void MarkAttached() => Generation++;

        /// <summary>Returns the generation that a release started now must still find to hand the id over.</summary>
        public int MarkDetached() => ++Generation;
    }
}
