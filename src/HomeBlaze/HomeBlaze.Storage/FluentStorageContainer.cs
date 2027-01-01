using System.Collections.Immutable;
using System.ComponentModel;
using System.Text;
using System.Text.Json;
using FluentStorage;
using FluentStorage.Storage;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using HomeBlaze.Abstractions.Metadata;
using HomeBlaze.Authorization.Abstractions;
using HomeBlaze.Services;
using HomeBlaze.Services.Metadata;
using HomeBlaze.Storage.Abstractions;
using HomeBlaze.Storage.Abstractions.Metadata;
using HomeBlaze.Storage.Files;
using HomeBlaze.Storage.Internal;
using HomeBlaze.Storage.Metadata;
using HomeBlaze.Storage.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Registry.Attributes;
using StoragePath = HomeBlaze.Storage.Internal.StoragePath;

namespace HomeBlaze.Storage;

/// <summary>
/// The root of a storage on a FluentStorage backend. Its subject tree follows the storage through reconcile
/// passes, and every change of the storage or the tree runs on one worker per connection.
/// </summary>
/// <remarks>
/// Every call on the storage is limited to 30 seconds. An operation whose call hits the limit fails with a
/// <see cref="TimeoutException"/>, and so does every operation that is called before that call has returned.
/// A write that failed this way can still reach the storage later.
/// </remarks>
[Category("System")]
[Description("Mounts a storage location and loads the files in it as subjects")]
[DisplayName("Storage")]
[SubjectIcon("Storage")]
[InterceptorSubject]
public partial class FluentStorageContainer :
    BackgroundService,
    IStorageContainer, IConfigurationWriter, ITitleProvider, IIconProvider, IConfigurable, IMetadataContainer, IMetadataStore,
    IChildMethodProvider
{
    private const string DeleteOperationName = "Delete";

    private static readonly MethodParameter[] DeleteParameters =
        [new MethodParameter { Name = "cancellationToken", Type = typeof(CancellationToken), IsRuntimeProvided = true }];

    private static readonly IReadOnlySet<string> NoPaths = new HashSet<string>();

    private readonly FileSubjectFactory _subjectFactory;
    private readonly IServiceProvider _serviceProvider;
    private readonly ConfigurableSubjectSerializer _serializer;
    private readonly ILogger<FluentStorageContainer>? _logger;
    private readonly TypeProvider _typeProvider;

    private readonly SemaphoreSlim _connectGate = new(1, 1);

    // Guards the status together with which connection is the current one, so that neither a pass of an ended
    // connection nor a connect that a Dispose overtook writes the status. Never held across an await.
    private readonly Lock _connectionLock = new();
    private bool _isDisposed;

    // True from StopAsync until the next StartAsync. Read in the same step that publishes a connection, so a
    // stop either keeps that connection from following its storage or finds it and stops it.
    private bool _isStopped;

    // Replaced as a whole by a reconnect and kept after it ended. An operation reads the field once and uses
    // only what it read, so its item never touches the index or the client of a later connection.
    private volatile StorageConnection? _connection;

    // Stateless, so a race of two first uses only creates an equal second instance.
    private SecretPageConverter? _pageConverter;

    internal StorageConnection Connection => _connection is { IsEnded: false } connection
        ? connection
        : throw new StorageRefusedException("Storage not connected");

    /// <summary>The clock for timeouts and timers. Read when the storage connects.</summary>
    internal TimeProvider TimeProvider { get; set; } = TimeProvider.System;

    /// <summary>Applies and writes the metadata of this storage.</summary>
    internal StorageMetadataStore MetadataStore { get; }

    /// <summary>Converts the plaintext secrets of a page. Created on first use, which needs the <see cref="MarkdownContentParser"/> service.</summary>
    internal SecretPageConverter PageConverter
        => _pageConverter ??= new SecretPageConverter(_serializer, _serviceProvider.GetRequiredService<MarkdownContentParser>().FindType);

    /// <summary>Wraps the storage client when the storage connects.</summary>
    internal Func<IStore, IStore>? ClientDecorator { get; set; }

    /// <inheritdoc cref="TimeLimitedStore.IsUnresponsive"/>
    internal bool IsStorageUnresponsive => _connection is { IsStorageUnresponsive: true };

    /// <summary>Gets whether the caller runs within work of the worker of the current connection.</summary>
    internal bool IsCallFromWithinWorkerItem => _connection?.Worker.IsCallFromWithinItem == true;

    /// <inheritdoc cref="StorageConnection.SimulateFileWatcherError"/>
    internal void SimulateFileWatcherError(Exception exception) => _connection?.SimulateFileWatcherError(exception);

    /// <summary>
    /// Storage type identifier (e.g., "disk", "azure-blob").
    /// </summary>
    [Configuration]
    public partial string StorageType { get; set; }

    /// <summary>
    /// Connection string or path for the storage.
    /// </summary>
    [Configuration]
    public partial string ConnectionString { get; set; }

    /// <summary>
    /// Container name (for cloud storage).
    /// </summary>
    [Configuration]
    public partial string? ContainerName { get; set; }

    /// <summary>
    /// Whether file system watching is enabled. Default is true.
    /// </summary>
    [Configuration]
    public partial bool EnableFileWatching { get; set; }

    /// <summary>
    /// How often the storage is compared with the subject tree without any file event, in seconds.
    /// Covers changes the file watcher never reports. Default is 300. Zero or a negative value switches it off.
    /// </summary>
    [Configuration]
    public partial int ReconcileIntervalSeconds { get; set; }

    /// <summary>
    /// Child subjects (files and folders).
    /// </summary>
    [InlinePaths]
    [State]
    public partial Dictionary<string, IInterceptorSubject> Children { get; set; }

    /// <summary>
    /// Current status of the storage.
    /// </summary>
    [State]
    public partial StorageStatus Status { get; set; }

    /// <inheritdoc />
    public partial ImmutableArray<string> ChildOrder { get; private set; }

    /// <inheritdoc />
    public IReadOnlyCollection<string> ChildNames => [.. Children.Keys];

    public string Title => string.IsNullOrEmpty(ConnectionString)
        ? "Storage"
        : Path.GetFileName(ConnectionString.TrimEnd('/', '\\'));

    public string IconName => "Storage";

    [Derived]
    public string IconColor => Status switch
    {
        StorageStatus.Connected => "Success",
        StorageStatus.Error => "Error",
        _ => "Warning"
    };

    public FluentStorageContainer(
        SubjectTypeRegistry typeRegistry,
        ConfigurableSubjectSerializer serializer,
        IServiceProvider serviceProvider,
        ILogger<FluentStorageContainer>? logger = null)
    {
        _subjectFactory = new FileSubjectFactory(typeRegistry, serializer, serviceProvider, logger);
        _serviceProvider = serviceProvider;
        _serializer = serializer;
        _logger = logger;
        _typeProvider = serviceProvider.GetRequiredService<TypeProvider>();
        MetadataStore = new StorageMetadataStore(this, logger);

        StorageType = "disk";
        ConnectionString = string.Empty;
        EnableFileWatching = true;
        ReconcileIntervalSeconds = 300;
        Children = new Dictionary<string, IInterceptorSubject>();
        Status = StorageStatus.Disconnected;
        ChildOrder = [];
    }
        
    /// <summary>
    /// Connects to the storage and follows it from then on.
    /// </summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_connectionLock)
        {
            _isStopped = false;
        }

        // Taken before base.StartAsync while the hosted service start still defers startup, so startup cannot
        // complete in between. Held until the first pass has loaded the files.
        var startupDeferral = ((IInterceptorSubject)this).Context.DeferStartupCompletion();
        try
        {
            await base.StartAsync(cancellationToken);
        }
        catch
        {
            startupDeferral.Dispose();
            throw;
        }

        // Bound to the ExecuteAsync of this start, so that one of an earlier start that ends late cannot release it.
        StartupGate.ReleaseWhenCompleted(startupDeferral, ExecuteTask!, _logger);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await ConnectAsync(stoppingToken);

        var context = ((IInterceptorSubject)this).Context;
        if (!context.IsStartupCompleted())
        {
            // Not awaited: startup waits for this ExecuteAsync to finish.
            _ = WarnAboutMissingTypesAfterStartupAsync(context, stoppingToken);
        }
    }

    /// <summary>
    /// Warns about the placeholders, the values and the page blocks whose type is still not loaded once startup has
    /// completed. Until then they are logged as information at most, because plugins may still add the types.
    /// </summary>
    private async Task WarnAboutMissingTypesAfterStartupAsync(IInterceptorSubjectContext context, CancellationToken stoppingToken)
    {
        try
        {
            await context.WaitForStartupAsync(stoppingToken);
            if (_connection is not { IsEnded: false } connection)
            {
                return;
            }

            await connection.Worker.RunAsync(_ =>
            {
                foreach (var entry in connection.Index.Entries)
                {
                    if (entry.Subject is MarkdownFile { UnresolvedSubjectTypeNames.Count: > 0 } page)
                    {
                        _logger?.LogWarning(
                            "Blocks on the page {Path} are shown as errors because their types {Types} are still not loaded after startup completed.",
                            entry.Path, string.Join(", ", page.UnresolvedSubjectTypeNames));
                    }
                    else if (entry.Subject is UnknownSubject placeholder)
                    {
                        _logger?.LogWarning(
                            "{Path} is still shown as a placeholder after startup completed. {Reason}",
                            entry.Path, placeholder.TypeName.Length == 0 ? placeholder.Reason : $"Type '{placeholder.TypeName}': {placeholder.Reason}");
                    }
                    else
                    {
                        _subjectFactory.LogSkippedProperties(
                            this, entry.Path, [.. entry.SkippedProperties.Where(property => property.UnknownTypeNames.Count > 0)]);
                    }
                }

                return Task.CompletedTask;
            }, connection.Token);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopped before startup completed: nothing to report.
        }
        catch (Exception exception)
        {
            // Also a failed startup, which the root manager reports itself.
            _logger?.LogDebug(exception, "Skipped reporting the files that need types which are not loaded.");
        }
    }

    private void SubscribeToTypeChanges()
    {
        // Removed first, so that a start after a stop does not subscribe twice.
        _typeProvider.TypesChanged -= OnTypesChanged;
        _typeProvider.TypesChanged += OnTypesChanged;
    }

    private void OnTypesChanged(object? sender, EventArgs e)
    {
        // Without a connection, the first pass of the next one creates the subjects with the added types.
        if (_connection is not { IsEnded: false } connection)
        {
            return;
        }

        // Raised on the thread that added the types, which can run an item of this worker, such as the
        // ApplyConfigurationAsync of a plugin provider: queued from there, the pass would be refused.
        Task upgrade;
        using (ExecutionContext.SuppressFlow())
        {
            upgrade = Task.Run(() => UpgradeAsync(connection));
        }

        // Taken before returning, while the provider that added the types still defers startup, so that startup
        // completes only once the subjects of the added types have replaced their placeholders.
        StartupGate.ReleaseWhenCompleted(((IInterceptorSubject)this).Context.DeferStartupCompletion(), upgrade, _logger);
    }

    // A normal pass, which has its retries, status and logging, and sees the files as they are now.
    internal async Task UpgradeAsync(StorageConnection connection)
    {
        connection.Reconciler.RequestUpgrade();
        if (await ReconcileAsync(connection, NoPaths, allNamed: false) == ReconcileOutcome.Failed)
        {
            connection.NotifyPassFailed();
        }
    }

    /// <summary>
    /// Stops following the storage: neither a file event, the periodic timer nor added types start a pass any more, so
    /// the subject tree stays as it is. The connection stays open, so subjects can still be read and saved.
    /// <see cref="StartAsync"/> connects again and follows the storage as before.
    /// </summary>
    /// <remarks>
    /// A pass that is running or already queued on the worker still completes. What such a pass or an earlier
    /// one created and did not place is released after it, because no pass places it any more. An operation
    /// after the stop does not place it either.
    /// </remarks>
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        StorageConnection? connection;
        lock (_connectionLock)
        {
            _isStopped = true;
            connection = _connection;

            // Under the lock and after the flag, so that a connect that publishes meanwhile cannot subscribe again.
            _typeProvider.TypesChanged -= OnTypesChanged;
        }

        if (connection != null)
        {
            connection.StopTrigger();
            _ = ReleaseUnplacedSubjectsAsync(connection);
        }

        return base.StopAsync(cancellationToken);
    }

    // Not waited for by the stop: the worker can be held by a pass, or by a storage that does not answer.
    private async Task ReleaseUnplacedSubjectsAsync(StorageConnection connection)
    {
        try
        {
            await connection.Worker.RunAsync(
                _ =>
                {
                    connection.Reconciler.ReleaseUnplacedSubjects();
                    return Task.CompletedTask;
                },
                connection.Token);
        }
        catch (Exception exception)
        {
            // The end of a connection releases them as well.
            _logger?.LogDebug(exception, "The subjects that are not placed were not released when the storage was stopped");
        }
    }

    /// <summary>
    /// IConfigurable implementation - called after configuration properties are updated. Connects again when a
    /// setting of the connection has changed or <see cref="Status"/> is not <see cref="StorageStatus.Connected"/>,
    /// which rebuilds every subject. The status is also not connected after a pass that failed.
    /// </summary>
    /// <remarks>A container that was stopped does not follow its storage after this either, see <see cref="StopAsync"/>.</remarks>
    public Task ApplyConfigurationAsync(CancellationToken cancellationToken)
        => IsConnectedWith(Settings) ? Task.CompletedTask : ConnectAsync(isOnlyForChangedSettings: true, cancellationToken);

    private bool IsConnectedWith(StorageConnectionSettings settings)
        => Status == StorageStatus.Connected && _connection is { IsEnded: false } connection && connection.Settings == settings;

    private StorageConnectionSettings Settings
        => new(StorageType, ConnectionString, ContainerName, EnableFileWatching, ReconcileIntervalSeconds);

    private string ResolveStorageDirectory(string connectionString)
    {
        var baseDirectory = ((IInterceptorSubject)this).Context.TryGetService<IDataDirectoryProvider>()?.DataDirectory
            ?? Directory.GetCurrentDirectory();

        return Path.GetFullPath(connectionString, baseDirectory);
    }

    /// <summary>
    /// Initializes the storage client based on configuration and loads the subject tree. A connection that
    /// exists is ended first, and its running work has finished before the new one starts.
    /// </summary>
    /// <remarks>A container that was stopped does not follow its storage after this either, see <see cref="StopAsync"/>.</remarks>
    /// <exception cref="ObjectDisposedException">The container is disposed.</exception>
    public Task ConnectAsync(CancellationToken cancellationToken)
        => ConnectAsync(isOnlyForChangedSettings: false, cancellationToken);

    private async Task ConnectAsync(bool isOnlyForChangedSettings, CancellationToken cancellationToken)
    {
        // Read once, so the connection is created with exactly the settings it is later compared by.
        var settings = Settings;
        if (!settings.IsInMemory && string.IsNullOrWhiteSpace(settings.ConnectionString))
            throw new InvalidOperationException("ConnectionString is not configured");

        // One connect at a time: two of them would each end the same connection and both start a new one.
        await _connectGate.WaitAsync(cancellationToken);
        try
        {
            // Decided here and not before the wait: the connect that this one waited for has done the work.
            if (!isOnlyForChangedSettings || !IsConnectedWith(settings))
            {
                await ReplaceConnectionAsync(settings, cancellationToken);
            }
        }
        finally
        {
            _connectGate.Release();
        }
    }

    private async Task ReplaceConnectionAsync(StorageConnectionSettings settings, CancellationToken cancellationToken)
    {
        StorageConnection? previous;
        lock (_connectionLock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            previous = _connection;
        }

        // Ended before the status is written, so a pass of it that completes now does not overwrite the status.
        previous?.End();

        lock (_connectionLock)
        {
            if (!_isDisposed)
            {
                Status = StorageStatus.Initializing;
            }
        }

        StorageConnection? connection = null;
        try
        {
            // A reconnect starts from scratch. The item that the previous worker is running still assigns to
            // the tree, so it has to finish before the first pass of the new connection starts.
            if (previous != null)
            {
                await previous.EndAsync(cancellationToken);
            }

            var storageDirectory = settings.IsInMemory ? null : ResolveStorageDirectory(settings.ConnectionString);
            var client = settings.StorageType switch
            {
                "disk" or "filesystem" => StorageFactory.Disk(storageDirectory!),
                "inmemory" => StorageFactory.InMemory(),
                _ => throw new NotSupportedException($"Storage type '{settings.StorageType}' is not supported")
            };

            client = ClientDecorator?.Invoke(client) ?? client;

            connection = new StorageConnection(
                settings, client, storageDirectory, this, _subjectFactory, _serializer, TimeProvider, _logger);

            // Queued before the connection can be found, so that it is the first item of the worker: an
            // operation that ran before it would assign a tree that holds nothing of the storage yet. It
            // lists only once the connection follows its storage, so a change during startup leads to
            // another pass.
            var isPublished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var passCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, connection.Token);
            var firstPass = RunFirstPassAsync(connection, isPublished.Task, passCancellation.Token);
            try
            {
                Publish(connection);

                // Before the first listing, so that a change during startup raises an event. Not within
                // Publish: a watcher on a storage that does not answer can stall while it starts, and would
                // hold the lock that a stop, a dispose and every change of the status wait for.
                connection.TryStartFileWatcher();
                isPublished.SetResult(true);
            }
            catch
            {
                isPublished.SetResult(false);
                throw;
            }

            _logger?.LogInformation("Connected to storage: {Type} at {Path}", settings.StorageType,
                settings.IsInMemory ? "(in-memory)" : storageDirectory);

            await firstPass;
        }
        catch (Exception exception)
        {
            var isCancelledByCaller = exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
            var wasStillInitializing = false;
            lock (_connectionLock)
            {
                // Only where the first pass has not written the status itself. Written here after it, the
                // status could replace that of a pass that ran in between.
                if (!_isDisposed && Status == StorageStatus.Initializing)
                {
                    Status = isCancelledByCaller ? StorageStatus.Disconnected : StorageStatus.Error;
                    wasStillInitializing = true;
                }
            }

            // The worker does not run an item whose caller has cancelled, so a first pass that was cancelled
            // before it started has not asked for its retry, as one that is cancelled while it runs does.
            if (isCancelledByCaller && wasStillInitializing)
            {
                connection?.NotifyPassFailed();
            }

            if (isCancelledByCaller)
            {
                _logger?.LogInformation("Connecting to the storage was cancelled");
            }
            else
            {
                _logger?.LogError(exception, "Failed to connect to storage");
            }

            throw;
        }
    }

    private Task RunFirstPassAsync(StorageConnection connection, Task<bool> isPublished, CancellationToken cancellationToken)
        => connection.Worker.RunAsync(async token =>
        {
            if (!await isPublished)
            {
                return;
            }

            try
            {
                await connection.Reconciler.ReconcileAsync(NoPaths, allNamed: false, token);
            }
            catch (Exception exception)
            {
                // Cancelled by the caller of the connect, or with the connection, whose status nobody reads.
                SetStatus(connection, token.IsCancellationRequested ? StorageStatus.Disconnected : StorageStatus.Error);

                // Also after a cancellation by the caller: unless the storage was stopped, the connection goes
                // on following it, and only another pass replaces that status.
                if (connection.GetOutcomeOfFailedPass(exception) == ReconcileOutcome.Failed)
                {
                    connection.NotifyPassFailed();
                }

                throw;
            }

            SetStatus(connection, StorageStatus.Connected);
            _logger?.LogInformation("Storage loaded: {Count} entries.", connection.Index.Entries.Count);
        }, cancellationToken);

    /// <summary>
    /// Makes the connection the current one and lets it follow its storage, unless the container is stopped.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The container is disposed. The connection is then disposed as well.</exception>
    private void Publish(StorageConnection connection)
    {
        lock (_connectionLock)
        {
            if (!_isDisposed)
            {
                _connection = connection;

                if (!_isStopped)
                {
                    connection.StartTrigger((namedPaths, allNamed) => ReconcileAsync(connection, namedPaths, allNamed));
                    SubscribeToTypeChanges();
                }

                return;
            }
        }

        // Dispose ran since this connect started and could not end a connection that did not exist yet.
        connection.Dispose();
        throw new ObjectDisposedException(nameof(FluentStorageContainer));
    }

    private void SetStatus(StorageConnection connection, StorageStatus status)
    {
        lock (_connectionLock)
        {
            if (!_isDisposed && ReferenceEquals(_connection, connection) && !connection.IsEnded && Status != status)
            {
                Status = status;
            }
        }
    }

    /// <summary>
    /// Runs one pass on the worker. A pass that fails is logged and sets <see cref="Status"/> to
    /// <see cref="StorageStatus.Error"/>, and the next pass tries again. A pass of a connection that has ended
    /// changes nothing.
    /// </summary>
    internal Task ReconcileAsync(IReadOnlySet<string>? namedPaths = null, bool allNamed = false)
        => _connection is { } connection ? ReconcileAsync(connection, namedPaths ?? NoPaths, allNamed) : Task.CompletedTask;

    /// <returns>How the pass ended. A pass that ended with its connection counts as finished.</returns>
    private async Task<ReconcileOutcome> ReconcileAsync(StorageConnection connection, IReadOnlySet<string> namedPaths, bool allNamed)
    {
        // Not on the worker, which a watcher that stalls while it starts would hold. Changes since the watcher
        // stopped have raised no event, so every file counts as named.
        allNamed |= connection.TryStartFileWatcher();

        var outcome = ReconcileOutcome.Finished;
        try
        {
            await connection.Worker.RunAsync(async token =>
            {
                try
                {
                    await connection.Reconciler.ReconcileAsync(namedPaths, allNamed, token);
                    SetStatus(connection, StorageStatus.Connected);
                    if (connection.Reconciler.IsUpgradeRequested)
                    {
                        outcome = ReconcileOutcome.Failed;
                    }
                }
                catch (Exception exception) when (!token.IsCancellationRequested)
                {
                    SetStatus(connection, StorageStatus.Error);
                    _logger?.LogError(exception, "Failed to reconcile the storage, another pass tries again");
                    outcome = connection.GetOutcomeOfFailedPass(exception);
                }
            }, connection.Token);
        }
        catch (Exception exception) when (connection.IsEnded)
        {
            _logger?.LogDebug(exception, "A pass ended with its connection");
        }

        return outcome;
    }

    /// <summary>
    /// Takes the metadata and the order from the <c>.metadata.json</c> in the root of the storage, or none without one.
    /// Called on the worker.
    /// </summary>
    internal void ApplyMetadata(StorageMetadataFile? file)
    {
        if (StorageMetadataApplier.ApplyOwn(this, ChildOrder, file) is { } childOrder)
        {
            ChildOrder = childOrder;
        }
    }

    /// <summary>
    /// IConfigurationWriter - Saves the file of the subject, or of the subject it is nested in through
    /// [Configuration] properties.
    /// </summary>
    /// <returns>False when no file in this storage contains the subject as configuration, such as a subject of a
    /// document or of a file that is no configurable subject, or the storage is not connected.</returns>
    /// <remarks>
    /// A value of the file that the subject could not take stays in the file as it is while its property is unchanged.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The property of such a value was changed, and the value needs a type that is not loaded or could not be created, so
    /// the file can hold only one of the two values; nothing is written.
    /// </exception>
    public async Task<bool> WriteConfigurationAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        var connection = _connection;
        if (connection is null or { IsEnded: true })
            return false;

        var isWritten = false;
        try
        {
            await connection.Worker.RunAsync(async token =>
            {
                // Only the subject of a file has an entry. A subject nested in its configuration is written with it.
                StorageEntry? entry = null;
                var fileSubject = subject.TryGetConfigurationOwner(candidate => connection.Index.TryGetEntry(candidate, out entry));
                // Only configuration is written here. A document, such as a Markdown page, writes itself, under its own rules.
                if (fileSubject is not IConfigurable || fileSubject is IStorageFile || entry is null)
                    return;

                var json = _serializer.Serialize(fileSubject, entry.SkippedProperties, out var keptProperties);
                var bytes = Encoding.UTF8.GetBytes(json);
                // No applied keys: the instance holds what is written, and the serializer drops null and unknown keys.
                // The policy compares the file subject only, so a nested subject that can need recreating is applied
                // from the file again, which creates the nested subjects anew as a hand edit does.
                var isNestedRecreatable = subject != fileSubject && ConfigurationUpdatePolicy.HasRecreateOnChangeProperties(subject.GetType());
                if (!isNestedRecreatable &&
                    ConfigurationUpdatePolicy.CanUpdateInPlace(
                        fileSubject.GetType(), json, entry.AppliedConfiguration, null, ConfigurationNaming.JsonProperty))
                {
                    await WriteAndRecordAsync(connection, entry, bytes, token);
                    entry.SkippedProperties = keptProperties;
                }
                else
                {
                    await WriteForRecreationAsync(connection, entry, bytes, token);
                }

                isWritten = true;

                _logger?.LogDebug("Saved subject to storage: {Path}", entry.Path);
            }, cancellationToken);
        }
        catch (OperationCanceledException) when (connection.IsEnded && !cancellationToken.IsCancellationRequested)
        {
            // The connection ended before the item ran, which is the same as no connection.
        }

        return isWritten;
    }

    /// <summary>
    /// Adds a new subject to storage at the specified path.
    /// </summary>
    /// <exception cref="ArgumentException">The path is hidden, temporary or the name of a metadata file, and would not be loaded again.</exception>
    /// <exception cref="InvalidOperationException">
    /// A file exists at the path, which a pass then loads when the storage did not know it yet, or its key in the hierarchy is taken.
    /// </exception>
    public async Task AddSubjectAsync(string path, IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        var relativePath = StoragePath.Normalize(path);
        if (StoragePathFilter.IsIgnored(relativePath))
            throw new ArgumentException($"A subject at '{path}' would not be loaded again: the path is hidden or temporary.", nameof(path));

        if (StorageMetadataPath.IsReservedSubjectPath(relativePath))
            throw new ArgumentException($"A subject at '{path}' could be read as a metadata file: names that end with '.metadata', in any case, are reserved.", nameof(path));

        var connection = Connection;
        await RunOperationAsync(connection, async token =>
        {
            if (connection.Index.TryGet(relativePath, out _))
                throw new InvalidOperationException($"A file already exists at '{path}'.");

            // Before the storage is asked, so that a taken key fails without a call into the storage.
            if (!connection.Reconciler.IsKeyFree(relativePath, subject))
                throw new InvalidOperationException($"A subject already exists at '{path}'.");

            if (await connection.Client.ObjectExists(relativePath, token))
            {
                // A file the index does not know, which no watcher reported, as CreateMarkdownFileAsync handles it.
                connection.NotifyChanged(relativePath);
                throw new InvalidOperationException($"A file already exists at '{path}'.");
            }

            var entry = new StorageEntry { Path = relativePath, IsFolder = false, Subject = subject };
            await WriteAndRecordAsync(connection, entry, Encoding.UTF8.GetBytes(_serializer.Serialize(subject)), token);

            connection.Index.EnsureFolders(relativePath);
            connection.Index.Set(entry);
            connection.Reconciler.Apply();

            _logger?.LogInformation("Added subject to storage: {Path}", relativePath);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public bool CanStoreMetadata(IInterceptorSubject subject) => MetadataStore.Applier.CanStoreMetadata(subject);

    /// <inheritdoc />
    public void ApplyStoredMetadata(IInterceptorSubject subject, string? propertyName)
        => MetadataStore.Applier.ApplyStoredMetadata(subject, propertyName);

    /// <inheritdoc />
    /// <remarks>
    /// Keeps the metadata of this storage and of its folders in their <c>.metadata.json</c>, and that of a subject
    /// stored as <c>X.json</c>, of the subjects inside it and of their properties in <c>X.metadata.json</c> beside it.
    /// </remarks>
    public Task SetMetadataAsync(IInterceptorSubject subject, string? propertyName, JsonElement values, CancellationToken cancellationToken)
        => MetadataStore.SetMetadataAsync(subject, propertyName, values, cancellationToken);

    // Recording version and hash is what keeps the event that this write raises from reloading the subject.
    internal async Task WriteAndRecordAsync(
        StorageConnection connection, StorageEntry entry, byte[] content, CancellationToken cancellationToken)
    {
        await WriteAsync(connection, entry.Path, content, cancellationToken);

        entry.Hash = StorageHash.Compute(content);
        if (entry.Subject is IConfigurable && StoragePath.IsJson(entry.Path))
        {
            entry.AppliedConfiguration = Encoding.UTF8.GetString(content);
        }

        try
        {
            entry.Version = await connection.Reconciler.GetVersionAsync(entry.Path, cancellationToken);
        }
        catch (Exception exception)
        {
            // The file is written, so this is no failure of the write. Without a version the next pass
            // compares the file by its hash and finds what was written.
            entry.Version = default;
            _logger?.LogDebug(exception, "Failed to read the version of the written file: {Path}", entry.Path);
        }
    }

    // Writes the file as anyone else would and applies it as a hand edit: the reload creates the subject again, or a
    // nested subject anew inside the file subject that takes the configuration in place. Called on the worker.
    private async Task WriteForRecreationAsync(
        StorageConnection connection, StorageEntry entry, byte[] content, CancellationToken cancellationToken)
    {
        // Recorded again only once the subject was replaced: whatever fails or is given up in between, the next
        // pass then loads the file again, as for WriteBlobCoreAsync.
        entry.Version = default;
        entry.Hash = null;

        await WriteAsync(connection, entry.Path, content, cancellationToken);

        var leavesWorkForPass = true;
        try
        {
            leavesWorkForPass = await connection.Reconciler.RefreshWrittenAsync(entry, content, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The configuration is written, so the caller gets no failure.
            _logger?.LogWarning(exception, "Failed to recreate the subject after writing: {Path}", entry.Path);
        }
        finally
        {
            if (leavesWorkForPass)
            {
                connection.NotifyChanged(entry.Path);
            }
        }
    }

    /// <summary>
    /// Runs an operation on the worker of the connection it was started for.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The connection ended before the operation was done, which is the same as no connection.
    /// </exception>
    internal static async Task RunOperationAsync(
        StorageConnection connection, Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        try
        {
            await connection.Worker.RunAsync(operation, cancellationToken);
        }
        catch (OperationCanceledException) when (connection.IsEnded && !cancellationToken.IsCancellationRequested)
        {
            throw new StorageRefusedException("Storage not connected");
        }
    }

    private static async Task WriteAsync(
        StorageConnection connection, string path, byte[] content, CancellationToken cancellationToken)
    {
        // Not disposed when the write fails, see TimeLimitedStore.
        var stream = new MemoryStream(content);
        try
        {
            await connection.Client.SetObject(path, stream, append: false, cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (CanHaveReachedStorage(exception))
        {
            connection.NotifyChanged(path);
            throw;
        }

        await stream.DisposeAsync();
    }

    // A call that failed can have changed the storage, and one that was given up can still do so. The pass
    // that finds out is asked for by the operation, because not every storage has a file watcher that would.
    internal static bool CanHaveReachedStorage(Exception exception)
        => exception is not (StorageRootUnavailableException or StorageUnresponsiveException { IsRefusal: true });

    /// <summary>
    /// IStorageContainer - Gets metadata about a blob.
    /// </summary>
    public async Task<BlobMetadata?> GetBlobMetadataAsync(string path, CancellationToken cancellationToken)
    {
        var relativePath = StoragePath.Normalize(path);
        if (relativePath.Length == 0)
            return null;

        // Through the client also for a storage on disk: a file subject can ask from its load on the worker,
        // and only a call on the client is limited.
        var blob = await Connection.Client.GetObjectInfo(relativePath, cancellationToken);
        return blob is null ? null : new BlobMetadata(blob.Size ?? 0, blob.DateModified?.UtcDateTime);
    }

    /// <summary>
    /// IStorageContainer - Reads a blob from storage.
    /// </summary>
    public async Task<Stream> ReadBlobAsync(string path, CancellationToken cancellationToken)
    {
        return await Connection.Client.OpenRead(path, cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Refreshes the subject of the file after the write. The content is held in memory while it is written. When the
    /// subject cannot be refreshed after the write, the write still succeeds, and the next pass loads the file again.
    /// </remarks>
    public async Task WriteBlobAsync(string path, Stream content, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, cancellationToken);
        await WriteBlobUnconvertedAsync(path, ConvertSecrets(path, buffer.ToArray()), cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Refreshes the subject of the file after the write. The content is copied. When the subject cannot be refreshed
    /// after the write, the write still succeeds, and the next pass loads the file again.
    /// </remarks>
    public async Task WriteBlobAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
        => await WriteBlobUnconvertedAsync(path, ConvertSecrets(path, content.ToArray()), cancellationToken);

    /// <summary>
    /// Replaces the plaintext secrets of a JSON file or a page by references, keeping the encoding and byte order mark.
    /// Returns the given bytes when the file is neither, holds no plaintext secret or is not valid text in its encoding.
    /// </summary>
    private byte[] ConvertSecrets(string path, byte[] bytes)
    {
        if (!StorageReconciler.IsConvertible(path) ||
            !TryDecodeExact(path, bytes, out var text, out var encoding, out var hasByteOrderMark))
        {
            return bytes;
        }

        return TryConvertSecrets(path, text, out var converted) ? StorageText.Encode(converted, encoding, hasByteOrderMark) : bytes;
    }

    /// <summary>
    /// Decodes the content of a file whose plaintext secrets are converted, and returns whether encoding the text gives
    /// the content back, which a converted write needs. Logs a warning when it does not.
    /// </summary>
    internal bool TryDecodeExact(string path, byte[] content, out string text, out Encoding encoding, out bool hasByteOrderMark)
    {
        text = StorageText.Decode(content, out encoding, out hasByteOrderMark);
        if (StorageText.IsExact(text, content, encoding, hasByteOrderMark))
        {
            return true;
        }

        _logger?.LogWarning("{Path} is not valid text in its encoding, so its plaintext secrets are not moved to the secret store; save it as UTF-8.", path);
        return false;
    }

    /// <summary>
    /// Replaces the plaintext secrets of the text of a JSON file or, for any other path, a page by references. Returns
    /// false, with <paramref name="converted"/> being <paramref name="text"/>, when it holds no plaintext secret.
    /// </summary>
    internal bool TryConvertSecrets(string path, string text, out string converted) => StoragePath.IsJson(path)
        ? _serializer.TryConvertSecrets(text, ConfigurationNaming.JsonProperty, out converted)
        : PageConverter.TryConvert(text, out converted);

    /// <summary>
    /// Writes a blob as it is and refreshes the subject of the file, for content whose secrets are already references,
    /// such as a block write of a page.
    /// </summary>
    /// <param name="path">The path of the blob.</param>
    /// <param name="bytes">The content, which nobody may change afterward: a write that was given up still reads it
    /// after the caller got its result, see TimeLimitedStore.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    internal async Task WriteBlobUnconvertedAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var connection = Connection;
        var relativePath = StoragePath.Normalize(path);

        await RunOperationAsync(connection, async token =>
        {
            var entry = connection.Index.TryGet(relativePath, out var found) && !found.IsFolder ? found : null;
            if (entry != null)
            {
                // Recorded again only once everything below has succeeded: whatever fails or is given up in
                // between, the next pass then loads the file again.
                entry.Version = default;
                entry.Hash = null;
            }

            await WriteAsync(connection, relativePath, bytes, token);
            _logger?.LogDebug("Wrote blob to storage: {Path}", relativePath);

            // The pass that does the rest is asked for here, because not every storage has a file watcher that
            // would: it loads a file that has no subject or whose subject could not be refreshed, and after a
            // subject was replaced it places an entry that waited for the key this freed.
            var leavesWorkForPass = true;
            try
            {
                leavesWorkForPass = entry?.Subject == null || await connection.Reconciler.RefreshWrittenAsync(entry, bytes, token);
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                // The bytes are written, so the caller gets no failure.
                _logger?.LogWarning(exception, "Failed to refresh the subject after writing: {Path}", relativePath);
            }
            finally
            {
                if (leavesWorkForPass)
                {
                    connection.NotifyChanged(relativePath);
                }
            }
        }, cancellationToken);
    }

    /// <summary>
    /// IStorageContainer - Deletes the file of a subject and removes the subject from Children.
    /// </summary>
    /// <remarks>
    /// A path without a subject in this storage is left alone and only logged: a folder, an ignored file, or a
    /// file that no pass has loaded yet.
    /// </remarks>
    public async Task DeleteBlobAsync(string path, CancellationToken cancellationToken)
    {
        var connection = Connection;
        var relativePath = StoragePath.Normalize(path);
        await RunOperationAsync(connection, token =>
        {
            if (connection.Index.TryGet(relativePath, out var entry) && entry is { IsFolder: false, Subject: not null })
                return DeleteEntryAsync(connection, entry, token);

            _logger?.LogWarning("Cannot delete blob - no subject at: {Path}", relativePath);
            return Task.CompletedTask;
        }, cancellationToken);
    }

    /// <summary>
    /// The name of the method with which agents set metadata,
    /// <see cref="SetMetadataAsync(string, string?, JsonElement, IUserPermissions, CancellationToken)"/>.
    /// </summary>
    public const string SetMetadataMethodName = "SetMetadata";

    /// <summary>
    /// Gets the message with which <see cref="SetMetadataAsync(string, string?, JsonElement, IUserPermissions, CancellationToken)"/>
    /// refuses a path at which it finds no subject, so that a caller that hides a subject refuses it alike.
    /// </summary>
    internal static string GetNoSubjectMessage(string path) => $"No subject at {NameList.Format([path])} in this storage.";

    /// <summary>
    /// Gets the message with which a metadata write refuses a property that the subject does not have, so that a
    /// caller that hides a property refuses it alike.
    /// </summary>
    internal static string GetNoPropertyMessage(string propertyName) => $"The subject has no property {NameList.Format([propertyName])}.";

    /// <summary>
    /// Sets metadata of a subject in this storage, or of one of its properties, for agents: see
    /// <see cref="SetMetadataAsync(IInterceptorSubject, string?, JsonElement, CancellationToken)"/>. A subject that a
    /// storage inside this one holds is written by that storage. The caller must be allowed to read the subject and the
    /// property it names and to write the metadata, see <see cref="IUserPermissions.CanWriteMetadata"/>; an order in the
    /// metadata of a folder may name only the children the caller may read.
    /// </summary>
    /// <param name="path">The path of the subject relative to this storage, empty for the storage itself.</param>
    /// <param name="property">The name of a property of the subject, or null for the subject.</param>
    /// <param name="values">A JSON object.</param>
    /// <param name="permissions">The permissions of the caller.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <exception cref="ArgumentException">
    /// The path is null or leads to no subject the caller may read, the values are no JSON object, or the write is
    /// refused; the message says why.
    /// </exception>
    [Operation(Title = "Set Metadata", Description = StorageMetadataMethods.SetMetadataDescription, Position = 3)]
    [Browsable(false)]
    public Task SetMetadataAsync(
        string path, string? property, JsonElement values, [FromServices] IUserPermissions permissions, CancellationToken cancellationToken)
        => StorageMetadataMethods.RunAsync(() => MetadataStore.SetMetadataAsync(path, property, values, permissions, cancellationToken));

    /// <summary>
    /// Finds the subjects and properties in this storage whose metadata the reader may read and, as the reader reads
    /// it, matches every filter that is given, for agents: see <see cref="MetadataSearch.Search"/>.
    /// </summary>
    /// <param name="tag">A tag in the tags of the metadata, or null.</param>
    /// <param name="key">A key that is set in the metadata, or null.</param>
    /// <param name="value">A string value, or a string in an array, of <paramref name="key"/>, else of any key, or null.</param>
    /// <param name="path">The path of a subject relative to this storage that the matches are at or below, or null.</param>
    /// <param name="permissions">The permissions of the reader.</param>
    /// <returns>
    /// The first 100 matches, in order, with the path of its subject relative to this storage, as <see cref="SetMetadataAsync(string, string?, JsonElement, IUserPermissions, CancellationToken)"/>
    /// takes it; none when <paramref name="path"/> is given and <see cref="MetadataSearch.ResolvePath"/> resolves it to no subject.
    /// </returns>
    [Query(Title = "Search Metadata", Description = StorageMetadataMethods.SearchMetadataDescription, Position = 6)]
    [Browsable(false)]
    public MetadataSearchMatch[] SearchMetadata(string? tag, string? key, string? value, string? path, [FromServices] IUserPermissions permissions)
    {
        var start = path is null ? this : MetadataSearch.ResolvePath(this, path);
        return start is null ? [] : StorageMetadataMethods.Search(this, start, tag, key, value, permissions);
    }

    /// <summary>
    /// Gets the names of the children of this storage that the reader may read, in the order in which they are shown,
    /// for agents.
    /// </summary>
    /// <param name="permissions">The permissions of the reader.</param>
    [Query(Title = "Get Order", Description = StorageMetadataMethods.GetOrderDescription, Position = 4)]
    [Browsable(false)]
    public string[] GetOrder([FromServices] IUserPermissions permissions)
        => StorageMetadataMethods.GetOrder(this, permissions);

    /// <summary>
    /// Sets the order of the children of this storage, for agents: see
    /// <see cref="MetadataStoreExtensions.SetOrderAsync"/>. The caller must be allowed to write the metadata of this
    /// storage, and each name must be a child the caller may read.
    /// </summary>
    /// <param name="names">The names of the children to show first.</param>
    /// <param name="permissions">The permissions of the caller.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <exception cref="ArgumentException">A name is refused, or the write is refused; the message says why.</exception>
    [Operation(Title = "Set Order", Description = StorageMetadataMethods.SetOrderDescription, Position = 5)]
    [Browsable(false)]
    public Task SetOrderAsync(string[] names, [FromServices] IUserPermissions permissions, CancellationToken cancellationToken)
        => StorageMetadataMethods.RunAsync(() => StorageMetadataMethods.SetOrderAsync(this, names, permissions, cancellationToken));

    /// <summary>
    /// Opens the create subject dialog to add new subjects to this storage.
    /// </summary>
    [Operation(Title = "Create", Icon = "Add", Position = 1, RequiresAdministration = true, RequiresUserInterface = true)]
    public Task CreateAsync([FromServices] ISubjectSetupService subjectSetupService, CancellationToken cancellationToken)
        => subjectSetupService.CreateSubjectsAndAddToStorageAsync(this, cancellationToken);

    /// <summary>
    /// Creates a Markdown file in the root folder of this storage and adds it as a page.
    /// </summary>
    /// <exception cref="ArgumentException">The name is not a plain file name ending in .md, the file exists, or the
    /// content is larger than <see cref="MarkdownFile.MaxContentSize"/> bytes or has blocks or other
    /// <see cref="MarkdownFile.ActiveContent"/>.</exception>
    /// <exception cref="InvalidOperationException">The storage is not connected.</exception>
    [Operation(Title = "Create Markdown File", Description = "Creates a new markdown file with the given name (ending in .md) and content in this folder.", Icon = "NoteAdd", Position = 2, RequiresAdministration = true)]
    public Task CreateMarkdownFileAsync(string name, string content, CancellationToken cancellationToken)
        => CreateMarkdownFileAsync(folderPath: string.Empty, name, content, cancellationToken);

    /// <summary>
    /// Creates a Markdown file in the folder at <paramref name="folderPath"/>, relative to the storage root, and adds it as a page.
    /// </summary>
    internal async Task CreateMarkdownFileAsync(string folderPath, string name, string content, CancellationToken cancellationToken)
    {
        MarkdownWriteRules.ValidateFileName(name, nameof(name));

        var bytes = MarkdownWriteRules.GetContentBytes(content, nameof(content));
        MarkdownWriteRules.EnsureNoActiveContent(content, MarkdownPageParser.Pipeline, nameof(content));
        var relativePath = StoragePath.Normalize(string.IsNullOrEmpty(folderPath) ? name : $"{folderPath.TrimEnd('/')}/{name}");
        if (StoragePathFilter.IsIgnored(relativePath))
            throw new ArgumentException($"A file in '{folderPath}' would not be loaded: the folder is hidden or temporary.", nameof(folderPath));

        var connection = Connection;
        await RunOperationAsync(connection, async token =>
        {
            // On the worker, so the checks, the write and the placement are one step for every other change of the storage.
            var subject = _subjectFactory.CreateFile(this, StoragePath.ToFullPath(relativePath));

            // A pass only needs to look at the path when the storage may hold a file that the index does not know.
            var isPassNeeded = false;
            try
            {
                if (subject is not MarkdownFile file)
                    throw new InvalidOperationException($"'{name}' is not loaded as a Markdown page by this storage.");

                if (connection.Index.TryGet(relativePath, out _))
                    throw new ArgumentException($"'{name}' already exists in this folder.", nameof(name));

                // Before the storage is asked, as for AddSubjectAsync.
                if (!connection.Reconciler.IsKeyFree(relativePath, subject))
                    throw new ArgumentException(GetKeyTakenMessage(connection, relativePath, name), nameof(name));

                if (await connection.Client.ObjectExists(relativePath, token))
                {
                    isPassNeeded = true;
                    throw new ArgumentException($"'{name}' already exists in this folder.", nameof(name));
                }

                var entry = new StorageEntry { Path = relativePath, IsFolder = false, Subject = subject };
                isPassNeeded = true;
                await WriteAndRecordAsync(connection, entry, bytes, token);

                // Not cancelled from here on: the file is written, and a cancel must not report that it was not.
                var hasVersion = entry.Version != default;
                file.FileSize = hasVersion ? entry.Version.Size : bytes.Length;
                file.LastModified = (hasVersion ? entry.Version.Modified?.UtcDateTime : null) ?? DateTime.UtcNow;
                await file.OnFileChangedAsync(CancellationToken.None);

                connection.Index.EnsureFolders(relativePath);
                connection.Index.Set(entry);
                connection.Reconciler.Apply();
            }
            catch
            {
                // Not placed, so nothing else would ever detach it. A file that was written is loaded by the next pass.
                if (!connection.Index.TryGetEntry(subject, out _))
                {
                    _subjectFactory.Release(subject);
                    if (isPassNeeded)
                    {
                        connection.NotifyChanged(relativePath);
                    }
                }

                throw;
            }

            _logger?.LogInformation("Created Markdown file: {Path}", relativePath);
        }, cancellationToken);
    }

    private static string GetKeyTakenMessage(StorageConnection connection, string relativePath, string name)
    {
        for (var parent = StoragePath.GetParent(relativePath); parent.Length > 0; parent = StoragePath.GetParent(parent))
        {
            if (connection.Index.TryGet(parent, out var folder) && !folder.IsFolder)
            {
                return $"'{name}' cannot be created: '{parent}' is a file and not a folder.";
            }
        }

        return $"'{name}' cannot be created: another subject in this folder, or the folder itself, already has its name in the tree.";
    }

    /// <summary>
    /// IStorageContainer - Deletes a subject by finding its path in the index.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The subject is not the subject of a file or folder in this storage, or it is a folder that is not empty.
    /// </exception>
    public async Task DeleteSubjectAsync(IInterceptorSubject subject, CancellationToken cancellationToken)
    {
        var connection = Connection;
        await RunOperationAsync(connection, token =>
        {
            if (!connection.Index.TryGetEntry(subject, out var entry))
                throw new InvalidOperationException("Subject not found in storage registry");

            return entry.IsFolder
                ? DeleteFolderAsync(connection, entry, token)
                : DeleteEntryAsync(connection, entry, token);
        }, cancellationToken);
    }

    // Only an empty folder, which has at most its own metadata file. Never recursive, so that a file that appeared since
    // the last pass makes the delete fail instead of being lost. Called on the worker.
    private async Task DeleteFolderAsync(StorageConnection connection, StorageEntry entry, CancellationToken cancellationToken)
    {
        var name = StoragePath.GetName(entry.Path);
        var folderPrefix = entry.Path + "/";
        var metadataPath = StorageMetadataPath.GetFolderFilePath(entry.Path);
        foreach (var other in connection.Index.Entries)
        {
            if (other.Path.StartsWith(folderPrefix, StringComparison.Ordinal) &&
                !string.Equals(other.Path, metadataPath, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"'{name}' cannot be deleted: the folder is not empty.");
            }
        }

        // Only a directory on disk has folders as such. On a bucket the folder is virtual and ends with its last object,
        // and deleting it there deletes every object below it.
        byte[]? metadata = null;
        if (connection.IsOnDisk)
        {
            // Before anything is deleted: files that the index never holds, such as hidden ones, are not seen as content,
            // and would make the delete of the directory fail after the metadata file is gone.
            var content = await connection.Client.ListObjects(new StorageListOptions { FolderPath = entry.Path }, cancellationToken);
            if (content.Exists(blob => !string.Equals(blob.FullPath, metadataPath, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"'{name}' cannot be deleted: the folder contains files that are not shown.");
            }

            if (connection.Index.TryGet(metadataPath, out var metadataEntry) && !metadataEntry.IsFolder)
            {
                metadata = await connection.Reconciler.ReadMetadataFileAsync(metadataPath, cancellationToken);
            }
        }

        await MetadataStore.DeleteFolderMetadataFileAsync(connection, entry.Path, cancellationToken);

        if (connection.IsOnDisk)
        {
            try
            {
                await connection.Client.DeleteDirectory(entry.Path, recursive: false, cancellationToken);
            }
            catch (Exception exception)
            {
                // A file can still have appeared since the listing, and the folder is then still there with its metadata.
                if (metadata is not null)
                {
                    await MetadataStore.RestoreFolderMetadataFileAsync(connection, entry.Path, metadata);
                }

                if (CanHaveReachedStorage(exception))
                {
                    connection.NotifyChanged(entry.Path);
                }

                throw;
            }
        }

        connection.Index.Remove(entry.Path);
        connection.Reconciler.Apply();
        _subjectFactory.Release(entry.Subject);

        // The key is free now, and an entry that waited for it is only loaded by a pass.
        connection.NotifyChanged(entry.Path);

        _logger?.LogDebug("Deleted folder from storage: {Path}", entry.Path);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Adds <c>Delete</c>, which requires confirmation and administration and deletes through <see cref="DeleteSubjectAsync"/>, to each
    /// subject that this storage holds in a file and to each of its folders, unless it has a delete operation or a property
    /// of that name already. The operation of a folder is enabled only while the folder is empty.
    /// A subject that keeps its <c>Delete</c> when it moves to another storage deletes through the storage that added it.
    /// </remarks>
    public void AddMethods(IInterceptorSubject subject)
    {
        if (subject.TryGetRegisteredSubject() is not { } registered ||
            registered.TryGetProperty(DeleteOperationName) is not null ||
            !MetadataStore.Applier.TryFindStoredSubject(registered, out var stored) ||
            !ReferenceEquals(stored, registered) ||
            registered.GetDeleteOperation(browsableOnly: false) is not null)
        {
            return;
        }

        var operation = new MethodMetadata(arguments => DeleteSubjectAsync(subject, (CancellationToken)arguments![0]!))
        {
            Kind = MethodKind.Operation,
            Purpose = OperationPurpose.Delete,
            PropertyName = DeleteOperationName,
            Title = "Delete",
            Description = subject is VirtualFolder
                ? "Deletes this empty folder from the storage."
                : "Deletes its file from the storage.",
            Icon = "Delete",
            RequiresConfirmation = true,
            RequiresAdministration = true,
            Parameters = DeleteParameters,
        };

        var property = registered.AddProperty(DeleteOperationName, typeof(MethodMetadata), _ => operation, null);

        // A folder with something in it cannot be deleted, so the operation is offered only while it is empty.
        if (subject is VirtualFolder folder)
        {
            property.AddAttribute<bool>(KnownAttributes.IsEnabled, _ => folder.Children.Count == 0);
        }
    }

    private async Task DeleteEntryAsync(StorageConnection connection, StorageEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await connection.Client.DeleteObject(entry.Path, cancellationToken);
        }
        catch (Exception exception) when (CanHaveReachedStorage(exception))
        {
            connection.NotifyChanged(entry.Path);
            await MetadataStore.DeleteSidecarAsync(connection, entry, isFileKnownGone: false);
            throw;
        }

        // Before the tree follows, so that a failure of the tree cannot leave the metadata file behind.
        await MetadataStore.DeleteSidecarAsync(connection, entry, isFileKnownGone: true);

        connection.Index.Remove(entry.Path);
        connection.Reconciler.Apply();
        _subjectFactory.Release(entry.Subject);

        // The key is free now, and an entry that waited for it is only loaded by a pass.
        connection.NotifyChanged(entry.Path);

        _logger?.LogDebug("Deleted blob from storage: {Path}", entry.Path);
    }

    /// <summary>
    /// Ends the connection for good: a connect after this fails.
    /// </summary>
    public override void Dispose()
    {
        StorageConnection? connection;
        lock (_connectionLock)
        {
            _isDisposed = true;
            Status = StorageStatus.Disconnected;
            connection = _connection;

            // As in StopAsync, so that the type provider does not keep a disposed container.
            _typeProvider.TypesChanged -= OnTypesChanged;
        }

        // Ended outside the lock, because cancelling it runs code of the work it cancels.
        connection?.Dispose();
        base.Dispose();
    }

    /// <summary>
    /// Disposes the container and completes once the worker of its connection has stopped: the item that it was
    /// running has finished. A call into the storage that the item gave up can still be running, see
    /// <see cref="IsStorageUnresponsive"/>.
    /// </summary>
    internal Task DisposeAndWaitForWorkerAsync()
    {
        Dispose();
        return _connection?.Worker.StopAsync() ?? Task.CompletedTask;
    }
}
