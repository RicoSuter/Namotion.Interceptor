using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Logging;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.OpcUa.Client.Connection;
using Namotion.Interceptor.OpcUa.Client.Polling;
using Namotion.Interceptor.OpcUa.Client.ReadAfterWrite;
using Namotion.Interceptor.OpcUa.Client.Resilience;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Change;
using Opc.Ua;
using Opc.Ua.Client;

namespace Namotion.Interceptor.OpcUa.Client;

internal sealed class OpcUaSubjectClientSource : SubjectSourceBase, IOpcUaSubjectClientSource, IFaultInjectable, IAsyncDisposable
{
    private readonly IInterceptorSubject _subject;
    private readonly ILogger _logger;
    private readonly SourceOwnershipManager _ownership;

    private readonly OpcUaClientConfiguration _configuration;
    private readonly OpcUaSubjectLoader _subjectLoader;
    private readonly SubscriptionHealthMonitor _subscriptionHealthMonitor;

    private volatile SessionManager? _sessionManager;
    private volatile SubjectPropertyWriter? _propertyWriter;
    private OutboundWriter? _writer;

    // Released only through ReleaseStructureLock. Never waited for under the context's lifecycle lock, see OnSubjectDetaching.
    private readonly SemaphoreSlim _structureLock = new(1, 1);

    // Subjects detached while _structureLock was held, whose items and claims its holder removes before releasing it.
    private readonly ConcurrentQueue<IInterceptorSubject> _pendingDetachedSubjects = new();
    private volatile CancellationTokenSource? _reconnectCts; // Cancelled by KillAsync to abort in-flight reconnection
    private int _disposed; // 0 = false, 1 = true (thread-safe via Interlocked)

    private volatile bool _isStarted;

    // Whether a load found the root node and at least one node to monitor. Until then a reconnect loads the subject
    // again instead of rebuilding monitored items from owned properties, and the health loop retries the load with
    // _subjectLoadBackoff. Both are changed only under _structureLock.
    private volatile bool _isSubjectLoaded;
    private readonly HealthCheckBackoff _subjectLoadBackoff;

    // Whether a load ran outside the health loop's retry since the loop last waited for its interval: the first
    // connect's load, which the loop's first check follows at once, or a reconnect's. It counts as the retry of the
    // current check. Touched only by the first connect and the health loop.
    private bool _isSubjectLoadAttemptedThisCheck;

    private long _reconnectStartedTimestamp; // 0 = not reconnecting, otherwise Stopwatch timestamp when reconnection started (for stall detection)

    internal string OpcUaNodeIdKey { get; } = "OpcUaNodeId:" + Guid.NewGuid();

    internal SessionManager? SessionManager => _sessionManager;
    internal SourceOwnershipManager Ownership => _ownership;

    internal ReconnectionMetrics ReconnectionMetrics { get; } = new();

    // Owned here rather than by SessionManager, which is rebuilt on every connect attempt including
    // failed ones, so the totals they feed survive a reconnect storm.
    internal PollingMetrics PollingMetrics { get; } = new();

    internal ReadAfterWriteMetrics ReadAfterWriteMetrics { get; } = new();

    internal ThroughputCounter IncomingThroughput => Metrics.Incoming!;
    internal ThroughputCounter OutgoingThroughput => Metrics.Outgoing!;

    /// <summary>
    /// Forwards to the protected ReportConnectionLost transition seam for SessionManager, which
    /// holds this concrete source type but is not part of its inheritance hierarchy and so cannot
    /// call the protected member directly.
    /// </summary>
    internal void NotifyConnectionLost()
    {
        Metrics.MarkNotOperational();
        ReportConnectionLost();
    }

    /// <summary>
    /// Forwards a healthy-session report from <c>SessionManager</c> and the health check loop, which
    /// cannot reach the protected metrics directly. Same pattern as
    /// <see cref="NotifyConnectionLost"/>.
    /// </summary>
    internal void NotifySessionHealthy() => Metrics.MarkOperational();

    /// <summary>
    /// Drops liveness alone, for the paths that observe a session which is no longer usable but must
    /// not report a connection loss.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="NotifyConnectionLost"/> this leaves the state transition and the writer
    /// generation bump to the caller, so a caller that does neither can leave the source reading
    /// <see cref="Namotion.Interceptor.Connectors.Monitoring.SourceState.Synchronized"/> beside a
    /// client reporting itself as not operational.
    /// </remarks>
    internal void NotifySessionNotHealthy() => Metrics.MarkNotOperational();

    /// <summary>
    /// Records a failure swallowed by source-owned background work, unless that work is only failing
    /// because its lifetime is ending. Helper types use this instead of exposing the metrics writer.
    /// </summary>
    internal void ReportBackgroundError(Exception error) =>
        ReportBackgroundError(error, default);

    internal void ReportBackgroundError(Exception error, CancellationToken cancellationToken)
    {
        if (!cancellationToken.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
        {
            Metrics.ReportError(error);
        }
    }

    /// <inheritdoc />
    public override int WriteBatchSize => _writer?.WriteBatchSize ?? 0;

    /// <inheritdoc cref="SubjectSourceBase.Diagnostics" />
    public override OpcUaClientDiagnostics Diagnostics { get; }

    /// <inheritdoc />
    public ISession? CurrentSession => _sessionManager?.CurrentSession;

    /// <inheritdoc />
    public event EventHandler<OpcUaCurrentSessionChangedEventArgs>? CurrentSessionChanged;

    public OpcUaSubjectClientSource(IInterceptorSubject subject, OpcUaClientConfiguration configuration, ILogger logger)
        : base(
            subject.Context,
            logger,
            configuration.BufferTime,
            configuration.RetryTime,
            configuration.WriteRetryQueueSize,
            new ThroughputCounter(),
            new ThroughputCounter())
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);

        configuration.Validate();

        _subject = subject;
        _logger = logger;
        _configuration = configuration;

        _ownership = new SourceOwnershipManager(
            this,
            onReleasing: property =>
            {
                // Unregister from ReadAfterWriteManager FIRST (uses NodeId)
                if (property.TryGetPropertyData(OpcUaNodeIdKey, out var nodeIdObj) &&
                    nodeIdObj is NodeId nodeId)
                {
                    _sessionManager?.ReadAfterWriteManager?.UnregisterProperty(nodeId);
                }
                property.RemovePropertyData(OpcUaNodeIdKey);
            },
            onSubjectDetaching: OnSubjectDetaching);

        _subjectLoader = new OpcUaSubjectLoader(subject, configuration, _ownership, this, logger);
        _subscriptionHealthMonitor = new SubscriptionHealthMonitor(logger, ReportBackgroundError, configuration.SubscriptionHealthCheckInterval);
        _subjectLoadBackoff = new HealthCheckBackoff(HealthCheckBackoff.GetMaxGapChecks(configuration.SubscriptionHealthCheckInterval));

        Metrics.RegisterClaimedProperties(() => _ownership.Count);
        Metrics.RegisterResettable(ReconnectionMetrics);
        Metrics.RegisterResettable(PollingMetrics);
        Metrics.RegisterResettable(ReadAfterWriteMetrics);

        Diagnostics = new OpcUaClientDiagnostics(this, Metrics);
    }

    /// <summary>
    /// Removes the monitored and polled items of a detached subject. Runs under the context's lifecycle lock, before the
    /// ownership manager releases the subject's claims.
    /// </summary>
    private void OnSubjectDetaching(IInterceptorSubject subject)
    {
        // Never blocks on _structureLock: its holder may be this thread, inside a structural write of a load, or a thread
        // whose next structural write waits for the lifecycle lock this thread holds.
        if (_structureLock.Wait(0))
        {
            try
            {
                _sessionManager?.SubscriptionManager.RemoveItemsForSubject(subject);
            }
            finally
            {
                ReleaseStructureLock();
            }

            return;
        }

        // Stops the subject's notifications at once. The holder may still track and claim for the subject, so it repeats
        // the removal, and releases those claims, when it releases the lock.
        _sessionManager?.SubscriptionManager.RemoveItemsForSubject(subject);
        _pendingDetachedSubjects.Enqueue(subject);

        // The holder may have released the lock between the first attempt and the enqueue, without seeing the subject.
        if (_structureLock.Wait(0))
        {
            ReleaseStructureLock();
        }
    }

    /// <summary>
    /// Releases <c>_structureLock</c>, after removing the items and claims of the subjects detached while it was held.
    /// </summary>
    private void ReleaseStructureLock()
    {
        while (true)
        {
            try
            {
                RemovePendingDetachedSubjects();
            }
            finally
            {
                _structureLock.Release();
            }

            // A detach that enqueued after the removal above, and found the lock still held, leaves its subject to this.
            if (_pendingDetachedSubjects.IsEmpty || !_structureLock.Wait(0))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Removes the items and releases the claims of the subjects detached while <c>_structureLock</c> was held, which is
    /// what a detach does once no holder can track or claim for the subject any more. Must be called under the lock.
    /// </summary>
    private void RemovePendingDetachedSubjects()
    {
        if (_pendingDetachedSubjects.IsEmpty)
        {
            return;
        }

        var subjects = new HashSet<IInterceptorSubject>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        while (_pendingDetachedSubjects.TryDequeue(out var subject))
        {
            if (subjects.Add(subject))
            {
                _sessionManager?.SubscriptionManager.RemoveItemsForSubject(subject);
            }
        }

        foreach (var property in _ownership.Properties)
        {
            if (subjects.Contains(property.Subject))
            {
                _ownership.ReleaseSource(property);
            }
        }
    }

    /// <inheritdoc />
    public override IInterceptorSubject RootSubject => _subject;

    protected override async Task<IAsyncDisposable?> StartListeningAsync(SubjectPropertyWriter propertyWriter, CancellationToken cancellationToken)
    {
        Reset();

        // Without this, a previous attempt that reached the health loop before its initial load
        // failed would keep reporting as operational for the whole retry delay.
        Metrics.MarkNotOperational();

        _propertyWriter = propertyWriter;
        _logger.LogInformation("Connecting to OPC UA server at {ServerUrl}.", _configuration.ServerUrl);

        var sessionManager = new SessionManager(
            this, propertyWriter, _configuration, PollingMetrics, ReadAfterWriteMetrics, _logger);
        _sessionManager = sessionManager;
        _writer = new OutboundWriter(
            () => sessionManager.CurrentSessionWithLifetime,
            sessionManager.ReadAfterWriteManager,
            sessionManager.ScheduleFullStateSyncAfterResponseMismatch,
            _configuration,
            OpcUaNodeIdKey,
            OutgoingThroughput,
            _logger);

        try
        {
            var application = await _configuration.CreateApplicationInstanceAsync().ConfigureAwait(false);
            var session = await _sessionManager.CreateSessionAsync(application, _configuration, cancellationToken).ConfigureAwait(false);

            ReconnectionMetrics.RecordInitialConnection();
            _logger.LogInformation("Connected to OPC UA server successfully.");

            await LoadSubjectAndSubscribeAsync(sessionManager, session, cancellationToken).ConfigureAwait(false);

            _isStarted = true;

            var sessionManagerForLifetime = _sessionManager;
            return BackgroundTaskLifetime.Start(
                cancellationToken,
                _logger,
                RunHealthCheckLoopAsync,
                async () =>
                {
                    try { await sessionManagerForLifetime.DisposeAsync().ConfigureAwait(false); }
                    catch (Exception ex) { _logger.LogWarning(ex, "OPC UA session manager threw during listen-lifetime disposal."); }

                    // Reached on every way out of this attempt, including a failure raised after this
                    // method returned, which the retry loop records without touching liveness. Must
                    // stay after the disposal that latches the manager's disposed flag: an
                    // OnReconnectComplete still in flight would otherwise raise liveness again behind
                    // this call, and that stale rise would stand for the whole retry delay.
                    Metrics.MarkNotOperational();
                });
        }
        catch
        {
            // Not reported here: it rethrows into SubjectSourceBase.RunAsync, whose retry loop records
            // the same exception, so reporting it here as well would only duplicate it.
            await CleanupSessionManagerAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task CleanupSessionManagerAsync()
    {
        var sessionManager = _sessionManager;
        if (sessionManager is not null)
        {
            try { await sessionManager.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogWarning(ex, "OPC UA session manager threw during listen-failure cleanup."); }
            _sessionManager = null;
        }
    }

    /// <inheritdoc />
    public override async Task<Action?> LoadInitialStateAsync(CancellationToken cancellationToken)
    {
        var ownedProperties = GetOwnedPropertiesWithNodeIds();
        if (ownedProperties.Count == 0)
        {
            return null;
        }

        var (session, sessionLifetime) = _sessionManager?.CurrentSessionWithLifetime ?? default;
        if (session is null)
        {
            throw new InvalidOperationException("No active OPC UA session available.");
        }

        var itemCount = ownedProperties.Count;
        var nodesPerRead = OpcUaValueReader.GetNodesPerRead(session, itemCount);
        var readValues = new ReadValueIdCollection(nodesPerRead);
        var result = new Dictionary<RegisteredSubjectProperty, DataValue>(itemCount);
        for (var offset = 0; offset < itemCount; offset += nodesPerRead)
        {
            // Reused across reads: the previous read has completed, so the SDK no longer holds it.
            readValues.Clear();
            var take = Math.Min(nodesPerRead, itemCount - offset);
            for (var i = 0; i < take; i++)
            {
                readValues.Add(new ReadValueId
                {
                    NodeId = ownedProperties[offset + i].NodeId,
                    AttributeId = Opc.Ua.Attributes.Value
                });
            }

            // A mismatch fails the whole load, whose callers reload on failure, so the session is resynced anyway.
            var results = await OpcUaValueReader.ReadAsync(
                session, sessionLifetime, readValues, TimestampsToReturn.Source, cancellationToken).ConfigureAwait(false);

            for (var i = 0; i < results.Count; i++)
            {
                if (StatusCode.IsGood(results[i].StatusCode))
                {
                    result[ownedProperties[offset + i].Property] = results[i];
                }
            }
        }

        _logger.LogInformation("Successfully read {Count} OPC UA nodes from server.", itemCount);
        return () =>
        {
            foreach (var (property, dataValue) in result)
            {
                var value = _configuration.ValueConverter.ConvertToPropertyValue(dataValue.Value, property);
                property.SetValueFromSource(this, dataValue.SourceTimestamp, null, value);
            }

            _logger.LogInformation("Updated {Count} properties with OPC UA node values.", itemCount);
        };
    }

    /// <inheritdoc />
    public bool TryGetNodeId(PropertyReference property, [NotNullWhen(true)] out NodeId? nodeId)
    {
        if (property.TryGetPropertyData(OpcUaNodeIdKey, out var data) && data is NodeId resolved)
        {
            nodeId = resolved;
            return true;
        }

        nodeId = null;
        return false;
    }

    /// <summary>
    /// Gets all owned properties that have OPC UA NodeIds, for reading or recreating subscriptions.
    /// This avoids holding onto heavy MonitoredItem objects and allows GC of SDK objects.
    /// </summary>
    private List<(RegisteredSubjectProperty Property, NodeId NodeId)> GetOwnedPropertiesWithNodeIds()
    {
        var result = new List<(RegisteredSubjectProperty, NodeId)>();
        foreach (var property in _ownership.Properties)
        {
            if (property.TryGetPropertyData(OpcUaNodeIdKey, out var nodeIdObj) && 
                nodeIdObj is NodeId nodeId &&
                property.GetRegisteredProperty() is { } registeredProperty)
            {
                result.Add((registeredProperty, nodeId));
            }
        }
        return result;
    }

    /// <summary>
    /// Gets whether a load found the root node and at least one node to monitor.
    /// </summary>
    internal bool IsSubjectLoaded => _isSubjectLoaded;

    /// <summary>
    /// Browses the server from the root node, claims the properties it finds and returns their monitored items. A load
    /// that finds no root node or nothing to monitor, or that throws, advances the backoff of
    /// <see cref="TryLoadSubjectIfDueAsync"/>, and any load counts as the attempt of the current health check. Must be
    /// called under <c>_structureLock</c>.
    /// </summary>
    internal async Task<IReadOnlyList<MonitoredItem>> LoadSubjectFromServerAsync(ISession session, CancellationToken cancellationToken)
    {
        _isSubjectLoadAttemptedThisCheck = true;
        return await LoadSubjectCoreAsync(session, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<MonitoredItem>> LoadSubjectCoreAsync(ISession session, CancellationToken cancellationToken)
    {
        IReadOnlyList<MonitoredItem> monitoredItems;
        try
        {
            var rootNode = await _subjectLoader.TryGetRootNodeAsync(session, cancellationToken).ConfigureAwait(false);
            if (rootNode is null)
            {
                _subjectLoadBackoff.RecordFailure();
                _logger.LogWarning("Connected to OPC UA server but could not find the root node; the load is retried.");
                return [];
            }

            monitoredItems = await _subjectLoader.LoadSubjectAsync(_subject, rootNode, session, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _subjectLoadBackoff.RecordFailure();
            throw;
        }

        if (monitoredItems.Count == 0)
        {
            _subjectLoadBackoff.RecordFailure();
            _logger.LogWarning("No OPC UA monitored items found; the load is retried.");
            return monitoredItems;
        }

        _isSubjectLoaded = true;
        _subjectLoadBackoff.Reset();
        return monitoredItems;
    }

    /// <summary>
    /// Loads the subject as <see cref="LoadSubjectFromServerAsync"/> does and subscribes to what the load found, under
    /// <c>_structureLock</c>. Used by the first connect.
    /// </summary>
    internal async Task LoadSubjectAndSubscribeAsync(SessionManager sessionManager, Session session, CancellationToken cancellationToken)
    {
        await _structureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var monitoredItems = await LoadSubjectFromServerAsync(session, cancellationToken).ConfigureAwait(false);
            if (monitoredItems.Count > 0)
            {
                await sessionManager.CreateSubscriptionsAsync(monitoredItems, session, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ReleaseStructureLock();
        }
    }

    /// <summary>
    /// Loads the subject as <see cref="LoadSubjectFromServerAsync"/> does, unless another load already ran in this
    /// health check or the backoff after failed loads skips it, then returns null. Must be called under
    /// <c>_structureLock</c>, once per health check.
    /// </summary>
    internal async Task<IReadOnlyList<MonitoredItem>?> TryLoadSubjectIfDueAsync(ISession session, CancellationToken cancellationToken) =>
        _isSubjectLoadAttemptedThisCheck || _subjectLoadBackoff.ShouldSkip()
            ? null
            : await LoadSubjectCoreAsync(session, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Ends the current health check, before the health loop waits for its interval.
    /// </summary>
    internal void CompleteHealthCheck() => _isSubjectLoadAttemptedThisCheck = false;

    /// <summary>
    /// Creates the monitored items for a new session: from the owned properties once the subject is loaded, otherwise
    /// by loading the subject, whose backoff then starts over. Must be called under <c>_structureLock</c>.
    /// </summary>
    internal async Task<IReadOnlyList<MonitoredItem>> CreateMonitoredItemsForSessionAsync(ISession session, CancellationToken cancellationToken)
    {
        if (_isSubjectLoaded)
        {
            return CreateMonitoredItemsForReconnection();
        }

        // A new session is often a restarted server, which may have its nodes by now.
        _subjectLoadBackoff.Reset();
        return await LoadSubjectFromServerAsync(session, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates MonitoredItems for reconnection from owned properties.
    /// This recreates SDK objects on demand instead of holding them in memory.
    /// Used when a manual reconnect creates fresh subscriptions.
    /// </summary>
    private IReadOnlyList<MonitoredItem> CreateMonitoredItemsForReconnection()
    {
        var ownedProperties = GetOwnedPropertiesWithNodeIds();
        var monitoredItems = new List<MonitoredItem>(ownedProperties.Count);

        foreach (var (property, nodeId) in ownedProperties)
        {
            var monitoredItem = MonitoredItemFactory.Create(_configuration, nodeId, property, _subject);
            monitoredItems.Add(monitoredItem);
        }

        return monitoredItems;
    }

    private async Task RunHealthCheckLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var sessionManager = _sessionManager;
                var propertyWriter = _propertyWriter;
                if (sessionManager is not null && propertyWriter is not null && _isStarted)
                {
                    if (sessionManager.HasSessionsToDispose)
                    {
                        await sessionManager.DisposePendingSessionsAsync(stoppingToken).ConfigureAwait(false);
                    }

                    var isReconnecting = sessionManager.IsReconnecting;
                    var currentSession = sessionManager.CurrentSession;
                    var sessionIsConnected = currentSession?.Connected ?? false;

                    if (currentSession is not null && sessionIsConnected && !isReconnecting)
                    {
                        if (await HandleHealthySessionAsync(sessionManager, propertyWriter, stoppingToken).ConfigureAwait(false))
                        {
                            continue;
                        }
                    }
                    else if (!isReconnecting)
                    {
                        await HandleDeadSessionAsync(currentSession, sessionIsConnected, stoppingToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await HandleReconnectionStallDetectionAsync(sessionManager, currentSession, sessionIsConnected, stoppingToken).ConfigureAwait(false);
                    }
                }

                CompleteHealthCheck();
                await Task.Delay(_configuration.SubscriptionHealthCheckInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                ReportBackgroundError(ex, stoppingToken);
                _logger.LogError(ex, "Error during health check or session restart. Retrying after delay.");
                CompleteHealthCheck();
                try { await Task.Delay(_configuration.SubscriptionHealthCheckInterval, stoppingToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }

        _logger.LogInformation("OPC UA client health loop has stopped.");
    }

    /// <summary>
    /// Runs one health check on a connected session that is not reconnecting. Returns true if the next check should run
    /// at once instead of after the check interval.
    /// </summary>
    internal async Task<bool> HandleHealthySessionAsync(
        SessionManager sessionManager, SubjectPropertyWriter propertyWriter, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _reconnectStartedTimestamp, 0);

        await sessionManager.PerformFullStateSyncIfNeededAsync(cancellationToken).ConfigureAwait(false);

        // Re-read rather than taken from the caller's snapshot, because the full state sync above
        // clears the session when it fails. Kept ahead of the network-touching steps below, so a
        // throw in either cannot skip this tick's report and leave a client that is genuinely
        // serving subscription data reporting itself as down.
        sessionManager.ReportLivenessFromSessionState();

        if (sessionManager.SubscriptionManager.HasStoppedPublishing)
        {
            _logger.LogWarning(
                "OPC UA subscription has stopped publishing. Starting manual reconnection to recover notification flow...");
            await ReconnectSessionAsync(cancellationToken).ConfigureAwait(false);
            return sessionManager.IsConnected;
        }

        if (!_isSubjectLoaded &&
            !await RetrySubjectLoadAsync(sessionManager, propertyWriter, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        await _subscriptionHealthMonitor.CheckAndHealSubscriptionsAsync(
            sessionManager.Subscriptions,
            sessionManager.SubscriptionManager.IsTracked,
            sessionManager.SubscriptionManager.RegisterRecoveredItems,
            cancellationToken).ConfigureAwait(false);

        await sessionManager.SubscriptionManager
            .EscalatePersistentlyFailedItemsAsync(cancellationToken).ConfigureAwait(false);

        return false;
    }

    /// <summary>
    /// Retries the load of a subject that no load has found yet, as the backoff allows, and subscribes and reads what
    /// it finds. If subscribing or reading fails, the session is cleared, so the reconnect sets up the subscriptions
    /// from the properties the load claimed. Returns false if the session is gone, then the check must not use it.
    /// </summary>
    private async Task<bool> RetrySubjectLoadAsync(
        SessionManager sessionManager, SubjectPropertyWriter propertyWriter, CancellationToken cancellationToken)
    {
        var session = sessionManager.CurrentSession;
        if (session is null)
        {
            return false;
        }

        var isBuffering = false;
        try
        {
            await _structureLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var monitoredItems = await TryLoadSubjectIfDueAsync(session, cancellationToken).ConfigureAwait(false);
                if (monitoredItems is not { Count: > 0 })
                {
                    return true;
                }

                _logger.LogInformation("Found {Count} OPC UA nodes to monitor on a retried load.", monitoredItems.Count);

                // Started before the subscriptions exist, so their first notifications are buffered behind the read.
                propertyWriter.StartBuffering();
                isBuffering = true;
                await sessionManager.CreateSubscriptionsAsync(monitoredItems, session, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                ReleaseStructureLock();
            }

            await propertyWriter.LoadInitialStateAndResumeAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (isBuffering && !cancellationToken.IsCancellationRequested)
        {
            ReportBackgroundError(ex, cancellationToken);
            _logger.LogError(ex, "Failed to subscribe to the OPC UA nodes of a retried load. Clearing session for manual reconnection.");
            await sessionManager.ClearSessionAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }
    }

    private async Task HandleDeadSessionAsync(Session? currentSession, bool sessionIsConnected, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _reconnectStartedTimestamp, 0);
        _logger.LogWarning(
            "OPC UA session is dead (session={HasSession}, connected={IsConnected}). " +
            "Starting manual reconnection...",
            currentSession is not null,
            sessionIsConnected);

        await ReconnectSessionAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task HandleReconnectionStallDetectionAsync(SessionManager sessionManager, Session? currentSession, bool sessionIsConnected, CancellationToken cancellationToken)
    {
        var startedAt = Interlocked.Read(ref _reconnectStartedTimestamp);
        if (startedAt == 0)
        {
            Interlocked.CompareExchange(ref _reconnectStartedTimestamp, Stopwatch.GetTimestamp(), 0);
        }
        else
        {
            var elapsed = Stopwatch.GetElapsedTime(startedAt);
            if (elapsed > _configuration.MaxReconnectDuration)
            {
                if (sessionManager.TryForceResetIfStalled())
                {
                    _logger.LogWarning(
                        "SDK reconnection stalled (session={HasSession}, connected={IsConnected}, elapsed={Elapsed}s). " +
                        "Starting manual reconnection...",
                        currentSession is not null,
                        sessionIsConnected,
                        elapsed.TotalSeconds);

                    Interlocked.Exchange(ref _reconnectStartedTimestamp, 0);
                    await ReconnectSessionAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Restarts the session when connection is lost.
    /// Reuses existing SessionManager (CreateSessionAsync disposes old session internally).
    /// Thread-safe: Only called from single-threaded ExecuteAsync loop.
    /// </summary>
    private async Task ReconnectSessionAsync(CancellationToken cancellationToken)
    {
        var sessionManager = _sessionManager;
        if (sessionManager is null)
        {
            return;
        }

        var propertyWriter = _propertyWriter;
        if (propertyWriter is null)
        {
            return;
        }

        ReconnectionMetrics.RecordAttemptStart();

        // Create a linked CTS so KillAsync can cancel this reconnection mid-flight.
        // Without this, KillAsync disposes the session while we're still using it,
        // leading to BadSessionNotActivated errors and 60s hangs.
        using var reconnectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _reconnectCts = reconnectCts;

        // Prevent OnKeepAlive from triggering SDK reconnection during manual reconnection.
        // Without this, keep-alive on the newly created session can fire immediately,
        // triggering OnKeepAlive → BeginReconnect → OnReconnectComplete → AbandonCurrentSession,
        // which nullifies the session while we're still setting up subscriptions and loading state.
        // Report at detection, matching OnKeepAlive (see ReportConnectionLost remarks for why not
        // StartBuffering here).
        NotifyConnectionLost();

        sessionManager.SetReconnecting(true);

        try
        {
            var token = reconnectCts.Token;
            _logger.LogInformation("Restarting OPC UA session...");

            // Start collecting updates - any incoming subscription notifications will be buffered
            // until we complete the full state reload
            propertyWriter.StartBuffering();

            // Create new session (CreateSessionAsync disposes old session internally)
            var application = await _configuration.CreateApplicationInstanceAsync().ConfigureAwait(false);
            var session = await sessionManager.CreateSessionAsync(application, _configuration, token).ConfigureAwait(false);

            // Clear all read-after-write state - new session means old pending reads and registrations are invalid
            sessionManager.ReadAfterWriteManager?.ClearAll();

            _logger.LogInformation(
                "New OPC UA session created successfully (id={SessionId}, connected={Connected}).",
                session.SessionId,
                session.Connected);

            await _structureLock.WaitAsync(token).ConfigureAwait(false);
            try
            {
                // Recreate MonitoredItems from owned properties (avoids memory leak from holding SDK objects)
                var monitoredItems = await CreateMonitoredItemsForSessionAsync(session, token).ConfigureAwait(false);
                if (monitoredItems.Count > 0)
                {
                    await sessionManager.CreateSubscriptionsAsync(monitoredItems, session, token).ConfigureAwait(false);

                    _logger.LogInformation(
                        "Subscriptions recreated for {Count} requested monitored items.",
                        monitoredItems.Count);
                }
            }
            finally
            {
                ReleaseStructureLock();
            }

            await propertyWriter.LoadInitialStateAndResumeAsync(token).ConfigureAwait(false);

            ReconnectionMetrics.RecordSuccess();
            _logger.LogInformation("Session restart complete (id={SessionId}).", session.SessionId);
        }
        catch (OperationCanceledException) when (reconnectCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            ReconnectionMetrics.RecordAbandoned();
            _logger.LogInformation("Reconnection cancelled by kill. Will retry on next health check.");

            // Clear the session so health check can trigger a fresh reconnection attempt
            await sessionManager.ClearSessionAsync(cancellationToken).ConfigureAwait(false);

            return; // The health loop retries on its next tick.
        }
        catch (Exception ex)
        {
            // This token is the listen lifetime's, cancelled both when the source stops and when the
            // base retry loop tears the attempt down, and either cancels the kill source with it. What
            // lands here is then the cancellation a session, a lock wait or an initial load raises on
            // the way down rather than a genuine fault. Counted as abandoned instead of failed, so it
            // neither overwrites the sticky last error nor leaves an attempt without an outcome.
            if (cancellationToken.IsCancellationRequested)
            {
                ReconnectionMetrics.RecordAbandoned();
                _logger.LogInformation("Reconnection abandoned because the listen attempt is being torn down.");
            }
            else
            {
                ReconnectionMetrics.RecordFailure();
                ReportBackgroundError(ex, cancellationToken);
                _logger.LogError(ex, "Failed to restart session. Will retry on next health check.");
            }

            // Clear the session so health check can trigger a new reconnection attempt
            await sessionManager.ClearSessionAsync(cancellationToken).ConfigureAwait(false);

            return; // The health loop retries on its next tick.
        }
        finally
        {
            // Always clear the reconnecting flag when manual reconnection completes.
            // On failure paths, ClearSessionAsync already resets this, but the explicit
            // reset ensures it's always cleared (especially on the success path).
            sessionManager.SetReconnecting(false);
            _reconnectCts = null;
        }

        // Must stay after the finally cleared the reconnecting flag, so no reader sees the connector
        // reported as operational and reconnecting at once.
        sessionManager.ReportLivenessFromSessionState();
    }

    public override async ValueTask<WriteResult> WriteChangesAsync(ReadOnlyMemory<SubjectPropertyChange> changes, CancellationToken cancellationToken)
    {
        if (_writer is null)
        {
            return WriteResult.Failure(changes, new InvalidOperationException("OPC UA client not started."));
        }

        return await _writer.WriteChangesAsync(changes, cancellationToken).ConfigureAwait(false);
    }

    internal void OnCurrentSessionChanged(ISession? previousSession, ISession? currentSession)
    {
        var handler = CurrentSessionChanged;
        if (handler is null)
        {
            return;
        }

        try
        {
            handler(this, new OpcUaCurrentSessionChangedEventArgs(previousSession, currentSession));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OPC UA CurrentSessionChanged event handler threw an exception.");
        }
    }

    /// <inheritdoc />
    async Task IFaultInjectable.InjectFaultAsync(FaultType faultType, CancellationToken cancellationToken)
    {
        switch (faultType)
        {
            case FaultType.Kill:
                await KillSessionAsync().ConfigureAwait(false);
                break;
            case FaultType.Disconnect:
                await DisconnectTransportAsync(cancellationToken).ConfigureAwait(false);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(faultType), faultType, null);
        }
    }

    private async Task KillSessionAsync()
    {
        var sessionManager = _sessionManager;
        if (sessionManager != null)
        {
            _logger.LogWarning("Chaos: killing OPC UA client session.");

            var reconnectCts = _reconnectCts;
            if (reconnectCts is not null)
            {
                // Manual reconnection in progress — just cancel it.
                // ReconnectSessionAsync's catch block will handle cleanup via ClearSessionAsync.
                // Calling ClearSessionAsync here would race: it disposes the session that
                // ReconnectSessionAsync just created, causing BadSessionNotActivated on the
                // next read and triggering a permanent failure loop.
                try { await reconnectCts.CancelAsync().ConfigureAwait(false); }
                catch (ObjectDisposedException) { /* CTS disposed between check and cancel */ }
            }
            else
            {
                // No manual reconnection in progress, so clear the session directly.
                await sessionManager.ClearSessionAsync(CancellationToken.None).ConfigureAwait(false);

                // After the clear rather than before it, because the clear waits for the reconnection
                // lock and an SDK reconnect completing while it waits would raise liveness again on
                // the very session the clear is about to take away.
                Metrics.MarkNotOperational();

                // If ReconnectSessionAsync started between our _reconnectCts check and ClearSessionAsync,
                // cancel it to speed up recovery instead of waiting for it to fail naturally.
                var lateCts = _reconnectCts;
                if (lateCts is not null)
                {
                    try { await lateCts.CancelAsync().ConfigureAwait(false); }
                    catch (ObjectDisposedException) { /* CTS disposed between check and cancel */ }
                }
            }
        }
    }

    private async Task DisconnectTransportAsync(CancellationToken cancellationToken)
    {
        var sessionManager = _sessionManager;
        if (sessionManager != null)
        {
            if (sessionManager.IsReconnecting)
            {
                // Reconnection in progress — transport disconnect would destroy the session
                // being set up, causing the reconnection to fail. Skip is safe because the
                // reconnection itself will establish a fresh connection.
                _logger.LogDebug("Chaos: skipping disconnect during active reconnection.");
                return;
            }

            _logger.LogWarning("Chaos: disconnecting OPC UA client transport.");

            // Note: TOCTOU — reconnection could start between the IsReconnecting check and
            // DisconnectTransportAsync(). This is benign: the transport close triggers keep-alive
            // failure on the new session, which is caught and retried by the health check loop.
            await sessionManager.DisconnectTransportAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Forgets what earlier connect attempts loaded, at the start of a new one.
    /// </summary>
    internal void Reset()
    {
        _isStarted = false;
        _isSubjectLoaded = false;
        _subjectLoadBackoff.Reset();
        CleanupPropertyData();
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return; // Already disposed
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);

        var sessionManager = _sessionManager;
        if (sessionManager is not null)
        {
            await sessionManager.DisposeAsync().ConfigureAwait(false);
            _sessionManager = null;
        }

        // Clean up property data to prevent memory leaks
        // This ensures that property data associated with this OpcUaNodeIdKey is cleared
        // even if properties are reused across multiple source instances
        CleanupPropertyData();
        _ownership.Dispose();

        // No detach reaches the source once the ownership is disposed, and the claims are gone with it.
        _pendingDetachedSubjects.Clear();
        Dispose();
    }

    private void CleanupPropertyData()
    {
        foreach (var property in _ownership.Properties)
        {
            property.RemovePropertyData(OpcUaNodeIdKey);
        }
    }
}
