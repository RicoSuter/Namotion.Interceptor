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
/// directory, once the graph has settled.
/// </summary>
// After the registry, so that a storage container that leaves the graph is out of the registry when this handler wakes
// the settling to collect the containers again; before it, the settling could find the container again and wait on it.
[RunsAfter(typeof(SubjectRegistry))]
public sealed class SubjectDataDirectories : ISubjectDataDirectoryProvider, ILifecycleHandler
{
    private static readonly ConditionalWeakTable<Type, StrongBox<bool>> IdPropertyIsConfiguration = new();

    private readonly string _subjectsDirectory;
    private readonly Func<IInterceptorSubject, IConfigurationWriter?> _getConfigurationWriter;
    private readonly Func<IInterceptorSubject, CancellationToken, Task> _waitForHostedServicesStoppedAsync;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SubjectDataDirectories> _logger;

    private readonly CancellationTokenSource _stopping = new();
    private readonly Lazy<Task> _settled;
    private readonly ConditionalWeakTable<IDataDirectoryOwner, SemaphoreSlim> _assignmentLocks = new();

    private TaskCompletionSource _storageLeftGraph = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Creates the data folders of subjects in <paramref name="dataDirectory"/>.
    /// </summary>
    /// <param name="dataDirectory">The data directory that contains the <c>Subjects</c> folder.</param>
    /// <param name="waitForSettledAsync">Completes once the graph has settled. Called once, with a token that <see cref="Stop"/> cancels.</param>
    /// <param name="getConfigurationWriter">Gets the writer that saves the configuration containing a subject, or null when there is none.</param>
    /// <param name="waitForHostedServicesStoppedAsync">Completes once the hosted services of a detached subject have stopped.</param>
    /// <param name="timeProvider">The time provider for the warnings of long waits.</param>
    /// <param name="logger">The logger.</param>
    public SubjectDataDirectories(
        string dataDirectory,
        Func<CancellationToken, Task> waitForSettledAsync,
        Func<IInterceptorSubject, IConfigurationWriter?> getConfigurationWriter,
        Func<IInterceptorSubject, CancellationToken, Task> waitForHostedServicesStoppedAsync,
        TimeProvider timeProvider,
        ILogger<SubjectDataDirectories> logger)
    {
        ArgumentNullException.ThrowIfNull(dataDirectory);
        ArgumentNullException.ThrowIfNull(waitForSettledAsync);

        _subjectsDirectory = Path.Combine(dataDirectory, HomeBlazePaths.SubjectsDirectory);
        _settled = new Lazy<Task>(() => waitForSettledAsync(_stopping.Token));
        _getConfigurationWriter = getConfigurationWriter ?? throw new ArgumentNullException(nameof(getConfigurationWriter));
        _waitForHostedServicesStoppedAsync = waitForHostedServicesStoppedAsync ?? throw new ArgumentNullException(nameof(waitForHostedServicesStoppedAsync));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// Gets a task that completes when a storage container leaves the graph after this property was read.
    /// </summary>
    internal Task StorageLeftGraph => Volatile.Read(ref _storageLeftGraph).Task;

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The owner is not an interceptor subject, its <see cref="IDataDirectoryOwner.DataDirectoryId"/>
    /// property has no <see cref="ConfigurationAttribute"/>, its id is not 32 lowercase hexadecimal digits, or a new id could not be saved.</exception>
    /// <exception cref="NotSupportedException">The owner type has a <see cref="ConfigurationAttribute.RecreateOnChange"/> property.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled or <see cref="Stop"/> was called.</exception>
    public async Task<string> GetDataDirectoryAsync(IDataDirectoryOwner owner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var subject = owner as IInterceptorSubject ?? throw new InvalidOperationException(
            $"The data directory owner '{owner.GetType().FullName}' is not an interceptor subject.");

        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stopping.Token);
        await _settled.Value.WaitAsync(cancellation.Token).ConfigureAwait(false);

        ValidateOwnerType(subject);
        var id = await GetOrAssignIdAsync(owner, subject, cancellation.Token).ConfigureAwait(false);

        var directory = Path.Combine(_subjectsDirectory, id);
        Directory.CreateDirectory(directory);
        return directory;
    }

    /// <inheritdoc />
    public void HandleLifecycleChange(SubjectLifecycleChange change)
    {
        try
        {
            if (change.IsContextDetach && change.Subject is IStorageContainer)
            {
                Interlocked.Exchange(ref _storageLeftGraph, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            }
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to handle the lifecycle change of {Subject} for the subject data folders.", change.Subject);
        }
    }

    /// <summary>
    /// Cancels every waiting and every later <see cref="GetDataDirectoryAsync"/>. Deletes and releases nothing.
    /// </summary>
    public void Stop()
    {
        _stopping.Cancel();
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
                isWritten = await writer.WriteConfigurationAsync(subject, cancellationToken).ConfigureAwait(false);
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
