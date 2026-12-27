using System.Runtime.CompilerServices;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Storage.Abstractions;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Tracking.Lifecycle;

namespace HomeBlaze.Services.DataDirectories;

/// <summary>
/// Hands out the data folders of <see cref="IDataDirectoryOwner"/> subjects, <c>Subjects/&lt;id&gt;/</c> in the data
/// directory, once the graph has settled, to one owner instance at a time.
/// </summary>
// After the registry, so that a storage container that leaves the graph is out of the registry when this handler wakes
// the settling to collect the containers again; before it, the settling could find the container again and wait on it.
// The ownership relies on it as well, see DataDirectoryOwnership.
[RunsAfter(typeof(SubjectRegistry))]
public sealed class SubjectDataDirectories : ISubjectDataDirectoryProvider, ILifecycleHandler
{
    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> IdPropertyIsConfiguration = new();
    private static readonly TimeSpan SettlingWarningInterval = TimeSpan.FromSeconds(10);

    private readonly string _subjectsDirectory;
    private readonly Func<IInterceptorSubject, IConfigurationWriter?> _getConfigurationWriter;
    private readonly Func<CancellationToken, Task<IInterceptorSubject>> _waitForSettledAsync;
    private readonly Func<IInterceptorSubject, CancellationToken, Task> _waitForHostedServicesStoppedAsync;
    private readonly Func<IReadOnlyList<string>>? _describePendingSettling;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SubjectDataDirectories> _logger;
    private readonly DataDirectoryOwnership _ownership;

    private readonly CancellationTokenSource _stopping = new();
    private readonly Lazy<Task> _settled;
    private readonly ConditionalWeakTable<IDataDirectoryOwner, SemaphoreSlim> _assignmentLocks = new();

    private TaskCompletionSource _storageLeftGraph = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _settlingRequestCount;

    /// <summary>
    /// Creates the data folders of subjects in <paramref name="dataDirectory"/>.
    /// </summary>
    /// <param name="dataDirectory">The data directory that contains the <c>Subjects</c> folder.</param>
    /// <param name="waitForSettledAsync">Completes with the root once the graph has settled. Called once, with a token that <see cref="Stop"/> cancels.</param>
    /// <param name="getConfigurationWriter">Gets the writer that saves the configuration containing a subject, or null when there is none.</param>
    /// <param name="waitForHostedServicesStoppedAsync">Completes once the hosted services of a detached subject have stopped.</param>
    /// <param name="timeProvider">The time provider for the warnings of long waits.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="describePendingSettling">Names what the graph still waits for to settle, for the warning logged every
    /// 10 seconds while a request waits for it; null to name nothing.</param>
    public SubjectDataDirectories(
        string dataDirectory,
        Func<CancellationToken, Task<IInterceptorSubject>> waitForSettledAsync,
        Func<IInterceptorSubject, IConfigurationWriter?> getConfigurationWriter,
        Func<IInterceptorSubject, CancellationToken, Task> waitForHostedServicesStoppedAsync,
        TimeProvider timeProvider,
        ILogger<SubjectDataDirectories> logger,
        Func<IReadOnlyList<string>>? describePendingSettling = null)
    {
        ArgumentNullException.ThrowIfNull(dataDirectory);
        ArgumentNullException.ThrowIfNull(waitForHostedServicesStoppedAsync);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _subjectsDirectory = Path.Combine(dataDirectory, HomeBlazePaths.SubjectsDirectory);
        _waitForSettledAsync = waitForSettledAsync ?? throw new ArgumentNullException(nameof(waitForSettledAsync));
        _settled = new Lazy<Task>(SettleAsync);
        _getConfigurationWriter = getConfigurationWriter ?? throw new ArgumentNullException(nameof(getConfigurationWriter));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _waitForHostedServicesStoppedAsync = waitForHostedServicesStoppedAsync;
        _describePendingSettling = describePendingSettling;
        _timeProvider = timeProvider;
        _ownership = new DataDirectoryOwnership(waitForHostedServicesStoppedAsync, timeProvider, logger, _stopping.Token);
    }

    /// <summary>
    /// Gets a task that completes when a storage container leaves the graph after this property was read.
    /// </summary>
    internal Task StorageLeftGraph => Volatile.Read(ref _storageLeftGraph).Task;

    /// <inheritdoc />
    /// <remarks>
    /// A request of the instance that owns the id returns at once, whatever the token and <see cref="Stop"/>. While
    /// another instance owns the id, the request waits until that instance is detached and its hosted services have
    /// stopped, logging a warning every 10 seconds. A cancellation ends the request at once; the save of a new id that has
    /// started goes on, and the id is cleared again if it fails.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The owner is not an interceptor subject, its <see cref="IDataDirectoryOwner.DataDirectoryId"/>
    /// property has no <see cref="ConfigurationAttribute"/>, its id is not 32 lowercase hexadecimal digits, a new id could not be saved,
    /// or more than one attached owner declared the id when the graph settled.</exception>
    /// <exception cref="NotSupportedException">The owner type has a <see cref="ConfigurationAttribute.RecreateOnChange"/> property.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled or <see cref="Stop"/> was called before the owner owned the id.</exception>
    public async Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var subject = owner as IInterceptorSubject ?? throw new InvalidOperationException(
            $"The data directory owner '{owner.GetType().FullName}' is not an interceptor subject.");

        // Before the tokens are observed, so that the owner also gets its folder in its stop at the shutdown.
        if (owner.DataDirectoryId is { } currentId && _ownership.TryKeep(owner, subject, currentId))
        {
            return CreateDirectory(currentId);
        }

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping.Token);
        await WaitForSettledAsync(cancellation.Token).ConfigureAwait(false);

        ValidateOwnerType(subject);
        var id = await GetOrAssignIdAsync(owner, subject, cancellation.Token).ConfigureAwait(false);
        await _ownership.AcquireAsync(owner, subject, id, cancellation.Token).ConfigureAwait(false);
        return CreateDirectory(id);
    }

    /// <inheritdoc />
    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        try
        {
            if (change.IsContextAttach)
            {
                if (change.Subject is IDataDirectoryOwner attachedOwner)
                {
                    _ownership.Attached(attachedOwner);
                }

                return;
            }

            if (!change.IsContextDetach)
            {
                return;
            }

            if (change.Subject is IStorageContainer)
            {
                Interlocked.Exchange(ref _storageLeftGraph, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            }

            if (change.Subject is IDataDirectoryOwner owner)
            {
                _ownership.Detached(owner);
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to handle the lifecycle change of {Subject} for the subject data folders.", change.Subject);
        }
    }

    /// <summary>
    /// Starts waiting for the graph to settle, so that the startup duplicates are taken from the settled graph rather than
    /// at the first request.
    /// </summary>
    internal void StartSettling()
    {
        // Observed here, so a failed or cancelled settling that no request awaits is not an unobserved task exception.
        _settled.Value.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    /// <summary>
    /// Gets whether the folder of <paramref name="owner"/> may be deleted: the graph has settled, its id is not a startup
    /// duplicate, and no attached owner other than <paramref name="owner"/> declares the id.
    /// </summary>
    /// <param name="owner">The owner whose folder would be deleted.</param>
    internal bool IsDeletable(IDataDirectoryOwner owner) => _ownership.IsDeletable(owner);

    /// <summary>
    /// Deletes the data folders of deliberately deleted owners, each once the owner is detached and its hosted services
    /// have stopped, and only when <see cref="IsDeletable"/> allows it then. Owners without a valid id are skipped. Returns
    /// without waiting; a folder that cannot be deleted is logged and left behind, and <see cref="Stop"/> drops the deletions
    /// that have not run yet.
    /// </summary>
    /// <param name="owners">The deleted owners, collected before they were detached.</param>
    public void DeleteWhenReleased(IReadOnlyList<IDataDirectoryOwner> owners)
    {
        ArgumentNullException.ThrowIfNull(owners);

        // The deletions can wait for long, so they do not keep the flow of the caller, such as a storage operation.
        using (ExecutionContext.IsFlowSuppressed() ? (AsyncFlowControl?)null : ExecutionContext.SuppressFlow())
        {
            foreach (var owner in owners)
            {
                // Validated, so that no path outside the Subjects folder is ever deleted.
                if (owner is IInterceptorSubject subject && owner.DataDirectoryId is { } id && DataDirectoryIds.IsValid(id))
                {
                    // Started here, so that the wait covers the hosted services that the subject has now. Also for an
                    // owner that never asked for its folder, whose stop could still ask for it.
                    Task stopped;
                    try
                    {
                        stopped = _waitForHostedServicesStoppedAsync(subject, _stopping.Token);
                    }
                    catch (Exception exception)
                    {
                        stopped = Task.FromException(exception);
                    }

                    // On the thread pool, so that neither the walk of the graph nor the delete runs on the caller.
                    _ = Task.Run(() => DeleteWhenReleasedAsync(owner, subject, id, stopped));
                }
            }
        }
    }

    /// <summary>
    /// Cancels every waiting and every later <see cref="GetDataDirectoryAsync"/> other than one of the instance that owns
    /// the id, and drops the deletions of <see cref="DeleteWhenReleased"/> that have not run. Deletes and releases nothing.
    /// </summary>
    public void Stop()
    {
        _stopping.Cancel();
    }

    private async Task DeleteWhenReleasedAsync(IDataDirectoryOwner owner, IInterceptorSubject subject, string id, Task stopped)
    {
        try
        {
            try
            {
                await stopped.ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !_stopping.IsCancellationRequested)
            {
                // The hosting handler logs a failed stop; the subject no longer uses the folder either way.
                _logger.LogDebug(exception, "The hosted services of the deleted subject {Subject} failed to stop.", subject);
            }

            await _ownership.WaitUntilReleasedAsync(owner, _stopping.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            return;
        }

        if (_stopping.IsCancellationRequested)
        {
            return;
        }

        using var reservation = _ownership.TryReserveForDeletion(owner, subject, id);
        if (reservation is null)
        {
            _logger.LogDebug(
                "The data folder {DataDirectoryId} of the deleted subject {Subject} is kept: the graph has not settled, the id is a startup duplicate, or another subject declares or holds it.",
                id, subject);
            return;
        }

        try
        {
            Directory.Delete(Path.Combine(_subjectsDirectory, id), recursive: true);
            _logger.LogInformation("Deleted the data folder {DataDirectoryId} of the deleted subject {Subject}.", id, subject);
        }
        catch (DirectoryNotFoundException)
        {
            // Never created, as for a subject that never asked for its folder.
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "The data folder {DataDirectoryId} of the deleted subject {Subject} could not be deleted and is left behind.", id, subject);
        }
    }

    private string CreateDirectory(string id)
    {
        var directory = Path.Combine(_subjectsDirectory, id);
        Directory.CreateDirectory(directory);
        return directory;
    }

    private async Task WaitForSettledAsync(CancellationToken cancellationToken)
    {
        var settled = _settled.Value;
        if (settled.IsCompleted)
        {
            await settled.ConfigureAwait(false);
            return;
        }

        Interlocked.Increment(ref _settlingRequestCount);
        try
        {
            await settled.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _settlingRequestCount);
        }
    }

    private async Task SettleAsync()
    {
        var settling = _waitForSettledAsync(_stopping.Token);
        _ = WarnWhileSettlingAsync(settling);
        var root = await settling.ConfigureAwait(false);
        _ownership.Settle(root);
    }

    // Once per interval rather than per request, as every owner that stores data at its start waits here.
    private async Task WarnWhileSettlingAsync(Task settling)
    {
        using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
        try
        {
            while (true)
            {
                var delay = Task.Delay(SettlingWarningInterval, _timeProvider, delayCancellation.Token);
                if (await Task.WhenAny(settling, delay).ConfigureAwait(false) == settling)
                {
                    return;
                }

                await delay.ConfigureAwait(false);
                if (Volatile.Read(ref _settlingRequestCount) is var count and > 0)
                {
                    var pending = _describePendingSettling?.Invoke() ?? [];
                    _logger.LogWarning(
                        "{Count} data folder requests wait for the graph to settle; still loading: {Pending}.",
                        count, pending.Count > 0 ? string.Join(", ", pending) : "unknown");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped.
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to warn about the data folder requests that wait for the graph to settle.");
        }
        finally
        {
            delayCancellation.Cancel();
        }
    }

    private static void ValidateOwnerType(IInterceptorSubject subject)
    {
        var type = subject.GetType();

        // Saving the id through FluentStorageContainer would recreate such a subject, replacing the instance that asked.
        if (ConfigurationUpdatePolicy.HasRecreateOnChangeProperties(type))
        {
            throw new NotSupportedException(
                $"The subject type '{type.FullName}' has a configuration property marked RecreateOnChange, so it cannot own a data folder.");
        }

        if (!IsIdPropertyConfiguration(subject, type))
        {
            throw new InvalidOperationException(
                $"The property '{nameof(IDataDirectoryOwner.DataDirectoryId)}' of '{type.FullName}' has no [Configuration] attribute, so its data folder id would not be saved.");
        }
    }

    private static bool IsIdPropertyConfiguration(IInterceptorSubject subject, Type type)
    {
        if (IdPropertyIsConfiguration.TryGetValue(type, out var cached))
        {
            return cached.Value;
        }

        var property = subject.TryGetRegisteredSubject()?.TryGetProperty(nameof(IDataDirectoryOwner.DataDirectoryId)) ??
            throw new InvalidOperationException(
                $"The data directory owner '{type.FullName}' is not in a subject registry, so its '{nameof(IDataDirectoryOwner.DataDirectoryId)}' property cannot be checked.");

        var isConfiguration = property.ReflectionAttributes.Any(static attribute => attribute is ConfigurationAttribute);
        IdPropertyIsConfiguration.AddOrUpdate(type, new StrongBox<bool>(isConfiguration));
        return isConfiguration;
    }

    private async Task<string> GetOrAssignIdAsync(IDataDirectoryOwner owner, IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        // A concurrent request must not return while the id it reads is not saved yet.
        var assignmentLock = _assignmentLocks.GetValue(owner, static _ => new SemaphoreSlim(1, 1));
        await assignmentLock.WaitAsync(cancellationToken).ConfigureAwait(false);

        var assignment = AssignIdAsync(owner, subject, assignmentLock);
        try
        {
            // A writer may observe its token only once it starts to write, so the caller abandons the wait itself:
            // whatever is ahead of the write may be waiting for this caller to stop.
            return await assignment.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = assignment.ContinueWith(
                task => _logger.LogWarning(task.Exception, "Saving the data folder id of {Subject} failed after its request was canceled.", subject),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            throw;
        }
    }

    // Releases the assignment lock. Canceled only by Stop, as the save goes on when the request that started it is canceled.
    private async Task<string> AssignIdAsync(IDataDirectoryOwner owner, IInterceptorSubject subject, SemaphoreSlim assignmentLock)
    {
        try
        {
            var id = owner.DataDirectoryId;
            if (id is not null)
            {
                return DataDirectoryIds.IsValid(id) ? id : throw new InvalidOperationException(
                    $"The data folder id '{id}' of '{subject.GetType().FullName}' is not 32 lowercase hexadecimal digits; correct it or remove dataDirectoryId from its configuration.");
            }

            var writer = _getConfigurationWriter(subject) ?? throw new InvalidOperationException(
                $"No configuration writer saves '{subject.GetType().FullName}', so no data folder id can be assigned to it.");

            id = DataDirectoryIds.Create();
            owner.DataDirectoryId = id;

            var isWritten = false;
            try
            {
                isWritten = await writer.WriteConfigurationAsync(subject, _stopping.Token).ConfigureAwait(false);
            }
            finally
            {
                // An id that is not saved would point to other data on the next start.
                if (!isWritten)
                {
                    owner.DataDirectoryId = null;
                }
            }

            return isWritten ? id : throw new InvalidOperationException(
                $"The configuration of '{subject.GetType().FullName}' was not written, so its new data folder id is not saved and no data folder is handed out.");
        }
        finally
        {
            assignmentLock.Release();
        }
    }
}
