using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Packets;
using Namotion.Interceptor.Connectors;
using Namotion.Interceptor.Mqtt.Mapping;
using Namotion.Interceptor.Registry;
using Namotion.Interceptor.Registry.Abstractions;
using Namotion.Interceptor.Tracking.Performance;
using Namotion.Interceptor.Tracking.Change;

namespace Namotion.Interceptor.Mqtt.Client;

/// <summary>
/// MQTT client source that subscribes to an MQTT broker and synchronizes properties.
/// </summary>
internal sealed class MqttSubjectClientSource : SubjectSourceBase, IFaultInjectable, IAsyncDisposable
{
    // A broker matches each filter of a SUBSCRIBE against every retained message before it answers the packet, and
    // answers keep-alive pings only between packets.
    private const int SubscriptionBatchSize = 1000;

    // Pool for UserProperties lists to avoid allocations on hot path
    private static readonly ObjectPool<List<MqttUserProperty>> UserPropertiesPool
        = new(() => new List<MqttUserProperty>(1));

    private readonly IInterceptorSubject _subject;
    private readonly MqttClientConfiguration _configuration;
    private readonly ILogger _logger;

    private readonly MqttClientFactory _factory;

    private readonly ISubjectRegistry? _registry;

    // Entries carry the structure and mapper versions read before they were computed and are served only while both are
    // current, so an entry computed during a change is never served after it.
    private readonly ConcurrentDictionary<string, (PropertyReference Property, long StructureVersion, long MapperVersion)> _topicToProperty = new();
    private readonly ConcurrentDictionary<PropertyReference, (string? Topic, MqttPropertyMapping? Mapping, long StructureVersion, long MapperVersion)> _propertyToTopic = new();

    private readonly SourceOwnershipManager _ownership;

    // Publishes and retires the client/ownership pair atomically. Never held across an await or a
    // property commit, so user interceptors cannot participate in this lock order.
    private readonly Lock _transportPublicationLock = new();

    private volatile IMqttClient? _client;
    private volatile ConnectorCommitLease? _transportOwnership;
    private volatile Func<MqttApplicationMessageReceivedEventArgs, Task>? _applicationMessageHandler;
    private volatile SubjectPropertyWriter? _propertyWriter;
    private volatile MqttConnectionMonitor? _connectionMonitor;

    private int _disposed;

    public MqttSubjectClientSource(
        IInterceptorSubject subject,
        MqttClientConfiguration configuration,
        ILogger<MqttSubjectClientSource> logger)
        : base(subject.Context, logger, configuration.BufferTime, configuration.RetryTime, configuration.WriteRetryQueueSize)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);

        _subject = subject;
        _registry = subject.Context.TryGetService<ISubjectRegistry>();
        _configuration = configuration;
        _logger = logger;

        _factory = new MqttClientFactory();
        _ownership = new SourceOwnershipManager(
            this,
            onSubjectDetaching: CleanupTopicCachesForSubject);

        Metrics.RegisterClaimedProperties(() => _ownership.Count);

        configuration.Validate();
    }

    internal SourceOwnershipManager Ownership => _ownership;

    private void CleanupTopicCachesForSubject(IInterceptorSubject subject)
    {
        // Every detach raises the registry's structure version, so every entry is stale anyway. Clearing lets the
        // detached subject be collected without an O(n) scan.
        _propertyToTopic.Clear();
        _topicToProperty.Clear();
    }

    /// <inheritdoc />
    public override IInterceptorSubject RootSubject => _subject;

    /// <inheritdoc />
    public override int WriteBatchSize => 0; // No server-imposed limit for MQTT

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">The subject is not registered.</exception>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Checked here because StartListeningAsync failures are retried forever, so a source that can
        // resolve no topic would otherwise run silently subscribed to nothing.
        if (_subject.TryGetRegisteredSubject() is null)
        {
            throw new InvalidOperationException(
                "Cannot start MQTT client: the subject is not registered. Add WithRegistry() to the subject's context.");
        }

        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task<IAsyncDisposable?> StartListeningAsync(SubjectPropertyWriter propertyWriter, CancellationToken cancellationToken)
    {
        _propertyWriter = propertyWriter;

        IMqttClient? client = null;
        MqttConnectionMonitor? connectionMonitor = null;
        Func<MqttApplicationMessageReceivedEventArgs, Task>? applicationMessageHandler = null;
        ConnectorCommitLease? transportOwnership = null;
        try
        {
            // Claimed before connecting: the base class parks only writes to properties this source
            // owns, so claiming after a connect that keeps failing drops every write made meanwhile.
            var subscribeOptions = ClaimProperties(cancellationToken);

            (client, connectionMonitor, applicationMessageHandler, transportOwnership) =
                await CreateMqttConnectionAsync(cancellationToken).ConfigureAwait(false);
            Metrics.MarkOperational();
            await SubscribeAsync(subscribeOptions, cancellationToken).ConfigureAwait(false);

            var clientForLifetime = client;
            var monitorForLifetime = connectionMonitor;
            var applicationMessageHandlerForLifetime = applicationMessageHandler;
            var transportOwnershipForLifetime = transportOwnership;
            return BackgroundTaskLifetime.Start(
                cancellationToken,
                _logger,
                ct => RunMonitorWithKillRestartAsync(
                    clientForLifetime,
                    monitorForLifetime,
                    applicationMessageHandlerForLifetime,
                    transportOwnershipForLifetime,
                    ct),
                () => DisposeMqttConnectionAsync(
                    _client,
                    _connectionMonitor,
                    _applicationMessageHandler,
                    _transportOwnership,
                    clearPropertyWriter: true));
        }
        catch
        {
            await DisposeMqttConnectionAsync(
                client,
                connectionMonitor,
                applicationMessageHandler,
                transportOwnership,
                clearPropertyWriter: true).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<(
        IMqttClient Client,
        MqttConnectionMonitor Monitor,
        Func<MqttApplicationMessageReceivedEventArgs, Task> ApplicationMessageHandler,
        ConnectorCommitLease TransportOwnership)> CreateMqttConnectionAsync(
        CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Connecting to MQTT broker at {Host}:{Port}.",
            _configuration.BrokerHost,
            _configuration.BrokerPort);

        IMqttClient? client = null;
        Func<MqttApplicationMessageReceivedEventArgs, Task>? applicationMessageHandler = null;
        ConnectorCommitLease? transportOwnership = null;
        try
        {
            client = _factory.CreateMqttClient();
            transportOwnership = new ConnectorCommitLease();
            applicationMessageHandler = e => OnMessageReceivedAsync(client, transportOwnership, e);
            client.ApplicationMessageReceivedAsync += applicationMessageHandler;
            client.DisconnectedAsync += OnDisconnectedAsync;

            lock (_transportPublicationLock)
            {
                _client = client;
                _transportOwnership = transportOwnership;
                _applicationMessageHandler = applicationMessageHandler;
            }

            await client.ConnectAsync(GetClientOptions(), cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Connected to MQTT broker successfully.");

            var connectionMonitor = new MqttConnectionMonitor(
                client,
                _configuration,
                GetClientOptions,
                async ct => await OnReconnectedAsync(ct).ConfigureAwait(false),
                () =>
                {
                    Metrics.MarkNotOperational();
                    _propertyWriter?.StartBuffering();
                    return Task.CompletedTask;
                },
                Metrics.ReportError,
                _logger);
            _connectionMonitor = connectionMonitor;
            return (client, connectionMonitor, applicationMessageHandler, transportOwnership);
        }
        catch
        {
            await DisposeMqttConnectionAsync(
                client,
                connectionMonitor: null,
                applicationMessageHandler,
                transportOwnership,
                clearPropertyWriter: false)
                .ConfigureAwait(false);
            throw;
        }
    }

    private async Task RunMonitorWithKillRestartAsync(
        IMqttClient initialClient,
        MqttConnectionMonitor initialConnectionMonitor,
        Func<MqttApplicationMessageReceivedEventArgs, Task> initialApplicationMessageHandler,
        ConnectorCommitLease initialTransportOwnership,
        CancellationToken stoppingToken)
    {
        // stoppingToken (from the lifetime) breaks out for good on host shutdown
        // or when the listen lifetime is disposed by the base retry path.
        var client = initialClient;
        var connectionMonitor = initialConnectionMonitor;
        var applicationMessageHandler = initialApplicationMessageHandler;
        var transportOwnership = initialTransportOwnership;
        while (!stoppingToken.IsCancellationRequested)
        {
            var wasForceKilled = false;

            await RunAttemptAsync(stoppingToken, async attempt =>
            {
                try
                {
                    await connectionMonitor.MonitorConnectionAsync(attempt.Token).ConfigureAwait(false);
                    wasForceKilled = attempt.WasForceKilled;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                }
                catch (OperationCanceledException) when (attempt.WasForceKilled)
                {
                    wasForceKilled = true;
                }
            }).ConfigureAwait(false);

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            if (!wasForceKilled)
            {
                continue;
            }

            _logger.LogWarning("MQTT client force-killed. Replacing the transport connection...");
            Metrics.MarkNotOperational();
            _propertyWriter?.StartBuffering();
            await DisposeMqttConnectionAsync(
                client,
                connectionMonitor,
                applicationMessageHandler,
                transportOwnership,
                clearPropertyWriter: false)
                .ConfigureAwait(false);

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_configuration.ReconnectDelay, stoppingToken).ConfigureAwait(false);
                    (client, connectionMonitor, applicationMessageHandler, transportOwnership) =
                        await CreateMqttConnectionAsync(stoppingToken).ConfigureAwait(false);
                    await SubscribeToPropertiesAsync(stoppingToken).ConfigureAwait(false);

                    if (_propertyWriter is not null)
                    {
                        await _propertyWriter.LoadInitialStateAndResumeAsync(stoppingToken).ConfigureAwait(false);
                    }

                    Metrics.MarkOperational();
                    break;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception exception)
                {
                    Metrics.ReportError(exception);
                    _logger.LogError(exception, "Failed to replace the force-killed MQTT client connection.");
                    await DisposeMqttConnectionAsync(
                        _client,
                        _connectionMonitor,
                        _applicationMessageHandler,
                        _transportOwnership,
                        clearPropertyWriter: false)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private async ValueTask DisposeMqttConnectionAsync(
        IMqttClient? client,
        MqttConnectionMonitor? connectionMonitor,
        Func<MqttApplicationMessageReceivedEventArgs, Task>? applicationMessageHandler,
        ConnectorCommitLease? transportOwnership,
        bool clearPropertyWriter)
    {
        // The disconnect below cannot report this: the event handler is detached first, so
        // OnDisconnectedAsync never runs for a teardown.
        Metrics.MarkNotOperational();

        Task retirementTask;
        lock (_transportPublicationLock)
        {
            // Mark retirement before clearing the published identity. A final writer action either
            // acquired the lease first (and this teardown waits for it) or is rejected from now on.
            retirementTask = transportOwnership?.RetireAsync() ?? Task.CompletedTask;
            if (ReferenceEquals(_client, client) &&
                ReferenceEquals(_transportOwnership, transportOwnership))
            {
                _client = null;
                _transportOwnership = null;

                if (ReferenceEquals(_applicationMessageHandler, applicationMessageHandler))
                {
                    _applicationMessageHandler = null;
                }
            }
        }

        if (client is not null)
        {
            if (applicationMessageHandler is not null)
            {
                client.ApplicationMessageReceivedAsync -= applicationMessageHandler;
            }
            client.DisconnectedAsync -= OnDisconnectedAsync;
        }

        if (connectionMonitor is not null)
        {
            try { await connectionMonitor.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogWarning(ex, "MQTT connection monitor threw during disposal."); }
        }

        await retirementTask.ConfigureAwait(false);
        if (transportOwnership is not null)
        {
            AfterTransportCommitDrain?.Invoke();
        }

        if (client is not null)
        {
            try
            {
                if (client.IsConnected)
                {
                    await client.DisconnectAsync().ConfigureAwait(false);
                }
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Error disconnecting MQTT client during disposal."); }

            try { client.Dispose(); } catch { /* ignore */ }
        }

        if (ReferenceEquals(_connectionMonitor, connectionMonitor))
        {
            _connectionMonitor = null;
        }

        if (clearPropertyWriter)
        {
            _propertyWriter = null;
        }
    }

    /// <inheritdoc />
    public override Task<Action?> LoadInitialStateAsync(CancellationToken cancellationToken)
    {
        // Retained messages are received through the normal message handler: No separate initial load needed/possible
        return Task.FromResult<Action?>(null);
    }

    /// <inheritdoc />
    public override async ValueTask<WriteResult> WriteChangesAsync(ReadOnlyMemory<SubjectPropertyChange> changes, CancellationToken cancellationToken)
    {
        try
        {
            var client = _client;
            if (client is null || !client.IsConnected)
            {
                return WriteResult.Failure(changes, new InvalidOperationException("MQTT client is not connected."));
            }

            var length = changes.Length;
            if (length == 0) return WriteResult.Success;

            var messagesPool = ArrayPool<MqttApplicationMessage>.Shared;
            var userPropsArrayPool = ArrayPool<List<MqttUserProperty>?>.Shared;
            var changeIndicesPool = ArrayPool<int>.Shared;

            var messages = messagesPool.Rent(length);
            var changeIndices = changeIndicesPool.Rent(length); // Track which original change index each message corresponds to
            var userPropertiesArray = _configuration.SourceTimestampPropertyName is not null
                ? userPropsArrayPool.Rent(length)
                : null;

            var messageCount = 0;
            try
            {
                var changesSpan = changes.Span;

                // Build all messages first
                for (var i = 0; i < length; i++)
                {
                    var change = changesSpan[i];
                    var property = change.Property.TryGetRegisteredProperty();
                    if (property is null || property.CanContainSubjects)
                    {
                        continue;
                    }

                    var (topic, mapping) = TryGetTopicForProperty(change.Property);
                    if (topic is null) continue;

                    byte[] payload;
                    try
                    {
                        payload = _configuration.ValueConverter.Serialize(
                            change.GetNewValue<object?>(),
                            property.Type);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to serialize value for property {PropertyName}.", property.Name);
                        continue;
                    }

                    var message = new MqttApplicationMessage
                    {
                        Topic = topic,
                        PayloadSegment = new ArraySegment<byte>(payload),
                        QualityOfServiceLevel = mapping?.QualityOfService ?? _configuration.DefaultQualityOfService,
                        Retain = mapping?.Retain ?? _configuration.UseRetainedMessages
                    };

                    if (userPropertiesArray is not null)
                    {
                        var userProps = UserPropertiesPool.Rent();
                        userProps.Clear();
                        userProps.Add(new MqttUserProperty(
                            _configuration.SourceTimestampPropertyName!,
                            _configuration.SourceTimestampSerializer(change.ChangedTimestamp)));
                        message.UserProperties = userProps;
                        userPropertiesArray[messageCount] = userProps;
                    }

                    changeIndices[messageCount] = i;
                    messages[messageCount++] = message;
                }

                if (messageCount <= 0)
                    return WriteResult.Success;

                Exception? publishException = null;
                var failedStartIndex = messageCount; // Index where failures start (in message space)

#if USE_LOCAL_MQTTNET
                try
                {
                    await client.PublishMessagesAsync(
                        new ArraySegment<MqttApplicationMessage>(messages, 0, messageCount),
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    publishException = ex;
                    failedStartIndex = 0; // All failed
                }
#else
                for (var i = 0; i < messageCount; i++)
                {
                    try
                    {
                        await client.PublishAsync(messages[i], cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        publishException = ex;
                        failedStartIndex = i; // This and all remaining failed
                        break;
                    }
                }
#endif

                if (publishException is not null)
                {
                    // Build failed changes array from the failed message indices
                    var failedCount = messageCount - failedStartIndex;
                    var failedChanges = new SubjectPropertyChange[failedCount];
                    for (var i = 0; i < failedCount; i++)
                    {
                        failedChanges[i] = changes.Span[changeIndices[failedStartIndex + i]];
                    }
                    return failedStartIndex > 0
                        ? WriteResult.PartialFailure(failedChanges, publishException)
                        : WriteResult.Failure(failedChanges, publishException);
                }

                return WriteResult.Success;
            }
            finally
            {
                if (userPropertiesArray is not null)
                {
                    for (var i = 0; i < messageCount; i++)
                    {
                        if (userPropertiesArray[i] is { } list)
                        {
                            UserPropertiesPool.Return(list);
                        }
                    }
                    userPropsArrayPool.Return(userPropertiesArray);
                }

                changeIndicesPool.Return(changeIndices);
                messagesPool.Return(messages);
            }
        }
        catch (Exception ex)
        {
            return WriteResult.Failure(changes, ex);
        }
    }

    private Task SubscribeToPropertiesAsync(CancellationToken cancellationToken)
    {
        return SubscribeAsync(ClaimProperties(cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Claims every mapped property and returns the topic filters of the claimed topics, or
    /// <c>null</c> when there is nothing to subscribe. Idempotent: a re-claim of an owned property succeeds.
    /// </summary>
    private List<MqttTopicFilter>? ClaimProperties(CancellationToken cancellationToken)
    {
        var registeredSubject = _subject.TryGetRegisteredSubject();
        if (registeredSubject is null)
        {
            _logger.LogWarning("Subject is not registered. No MQTT subscriptions will be created.");
            return null;
        }

        // Read before the topics are computed, so that an entry computed during a change carries versions from before
        // the change ended, which no lookup after it matches.
        var structureVersion = _registry?.StructureVersion ?? 0;
        var mapperVersion = _configuration.Mapper.Version;

        var properties = registeredSubject
            .GetAllProperties()
            .Where(p => !p.CanContainSubjects && _configuration.Mapper.TryGetMapping(p, _subject, out _))
            .ToList();

        if (properties.Count == 0)
        {
            _logger.LogWarning("No MQTT properties found to subscribe.");
            return null;
        }

        var topicFilters = new List<MqttTopicFilter>(properties.Count);

        foreach (var property in properties)
        {
            var (topic, mapping) = TryGetTopicForProperty(property.Reference);
            if (topic is null) continue;

            if (!_ownership.ClaimSource(property.Reference))
            {
                // A disposal cancels before it disposes the ownership, which then rejects every claim.
                if (cancellationToken.IsCancellationRequested)
                {
                    continue;
                }

                _logger.LogError(
                    "Property {Subject}.{Property} already owned by another source. Skipping MQTT subscription.",
                    property.Subject.GetType().Name, property.Name);
                continue;
            }

            // Add first, then validate: a detach that cleared the caches before this insert would otherwise leave
            // the entry and the claim behind.
            var entry = (property.Reference, structureVersion, mapperVersion);
            _topicToProperty[topic] = entry;
            if (!IsRetainable(property.Subject))
            {
                _topicToProperty.TryRemove(KeyValuePair.Create(topic, entry));
                _ownership.ReleaseSource(property.Reference);
                continue;
            }

            var qos = mapping?.QualityOfService ?? _configuration.DefaultQualityOfService;
            topicFilters.Add(new MqttTopicFilterBuilder()
                .WithTopic(topic)
                .WithQualityOfServiceLevel(qos)
                .Build());
        }

        return topicFilters.Count > 0 ? topicFilters : null;
    }

    private async Task SubscribeAsync(List<MqttTopicFilter>? topicFilters, CancellationToken cancellationToken)
    {
        if (topicFilters is null)
        {
            return;
        }

        for (var start = 0; start < topicFilters.Count; start += SubscriptionBatchSize)
        {
            var subscribeOptionsBuilder = _factory.CreateSubscribeOptionsBuilder();
            var end = Math.Min(start + SubscriptionBatchSize, topicFilters.Count);
            for (var index = start; index < end; index++)
            {
                subscribeOptionsBuilder.WithTopicFilter(topicFilters[index]);
            }

            await _client!.SubscribeAsync(subscribeOptionsBuilder.Build(), cancellationToken).ConfigureAwait(false);
        }

        _logger.LogInformation("Subscribed to {Count} MQTT topics.", topicFilters.Count);
    }

    internal (string? Topic, MqttPropertyMapping? Mapping) TryGetTopicForProperty(PropertyReference propertyReference)
    {
        var structureVersion = _registry?.StructureVersion ?? 0;
        var mapperVersion = _configuration.Mapper.Version;
        if (_propertyToTopic.TryGetValue(propertyReference, out var cached) &&
            cached.StructureVersion == structureVersion &&
            cached.MapperVersion == mapperVersion)
        {
            return (cached.Topic, cached.Mapping);
        }

        // The caller's registration may predate the versions just read. One discarded by a detach and attach since
        // has no path, so its missing topic would be cached at the current versions and served until the next change.
        var currentProperty = propertyReference.TryGetRegisteredProperty();
        if (currentProperty is null)
        {
            return (null, null);
        }

        string? topic = null;
        MqttPropertyMapping? resolvedMapping = null;
        if (_configuration.Mapper.TryGetMapping(currentProperty, _subject, out var mapping) && mapping.Topic is not null)
        {
            topic = MqttHelper.BuildTopic(mapping.Topic, _configuration.TopicPrefix);
            resolvedMapping = mapping;
        }

        // Add first, then validate (guarantees no memory leak)
        var entry = (topic, resolvedMapping, structureVersion, mapperVersion);
        _propertyToTopic[propertyReference] = entry;
        if (!IsRetainable(propertyReference.Subject))
        {
            _propertyToTopic.TryRemove(KeyValuePair.Create(propertyReference, entry));
        }

        return (topic, resolvedMapping);
    }

    /// <summary>
    /// Whether the topic cache holds an entry for the property.
    /// </summary>
    internal bool HasCachedTopic(PropertyReference property) => _propertyToTopic.ContainsKey(property);

    /// <summary>
    /// Whether the property cache holds an entry for the topic.
    /// </summary>
    internal bool HasCachedProperty(string topic) => _topicToProperty.ContainsKey(topic);

    internal async ValueTask<PropertyReference?> TryGetPropertyForTopicAsync(string topic)
    {
        var structureVersion = _registry?.StructureVersion ?? 0;
        var mapperVersion = _configuration.Mapper.Version;
        var hasCached = _topicToProperty.TryGetValue(topic, out var cached);
        if (hasCached && cached.StructureVersion == structureVersion && cached.MapperVersion == mapperVersion)
        {
            return cached.Property;
        }

        var path = MqttHelper.StripTopicPrefix(topic, _configuration.TopicPrefix);
        var registered = _subject.TryGetRegisteredSubject();
        var property = registered is null
            ? null
            : await _configuration.Mapper.TryGetPropertyAsync(new MqttLookupKey(path), registered, CancellationToken.None).ConfigureAwait(false);
        var propertyReference = property?.Reference;

        // A missing path can become reachable after a structural change; only cache resolved properties.
        if (propertyReference is { } resolvedProperty)
        {
            var entry = (resolvedProperty, structureVersion, mapperVersion);
            _topicToProperty[topic] = entry;
            if (!IsRetainable(resolvedProperty.Subject))
            {
                _topicToProperty.TryRemove(KeyValuePair.Create(topic, entry));
            }
        }
        else if (hasCached)
        {
            // Removes only the stale entry, not one a concurrent lookup added since.
            _topicToProperty.TryRemove(KeyValuePair.Create(topic, cached));
        }

        return propertyReference;
    }

    /// <summary>
    /// Resolves the topic like <see cref="TryGetPropertyForTopicAsync"/>, and returns the property only when this source owns it.
    /// </summary>
    internal async ValueTask<PropertyReference?> TryGetOwnedPropertyForTopicAsync(string topic)
    {
        // After a structural change a topic can resolve to a property this client never claimed, and the client writes only properties it claimed.
        return await TryGetPropertyForTopicAsync(topic).ConfigureAwait(false) is { } property &&
            property.TryGetSource(out var owner) &&
            ReferenceEquals(owner, this)
            ? property
            : null;
    }

    /// <summary>
    /// Whether a cache entry for a property of <paramref name="subject"/> may stay. The reference count
    /// drops before LifecycleInterceptor.SubjectDetaching fires, where the caches are cleared, and the registry
    /// deregisters only after that. Only the count catches a lookup that inserts in between. The connector root is
    /// exempt: it is anchored to the context rather than to a property, so its count is zero for its whole life.
    /// </summary>
    private bool IsRetainable(IInterceptorSubject subject)
    {
        var registeredSubject = subject.TryGetRegisteredSubject();
        return registeredSubject is not null &&
            (registeredSubject.ReferenceCount > 0 || ReferenceEquals(subject, _subject));
    }

    private async Task OnMessageReceivedAsync(
        IMqttClient client,
        ConnectorCommitLease transportOwnership,
        MqttApplicationMessageReceivedEventArgs e)
    {
        var topic = e.ApplicationMessage.Topic;

        // Isolate per-message failures: a bad message must not escape into the MQTT receive loop and tear
        // down the subscription. No cancellation token flows in, so every failure is logged and skipped.
        try
        {
            if (await TryGetOwnedPropertyForTopicAsync(topic).ConfigureAwait(false) is not { } propertyReference)
            {
                return;
            }

            var registeredProperty = propertyReference.TryGetRegisteredProperty();
            if (registeredProperty is null)
            {
                return;
            }

            object? value;
            try
            {
                var payload = e.ApplicationMessage.Payload;
                value = _configuration.ValueConverter.Deserialize(payload, registeredProperty.Type);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to deserialize MQTT message for topic {Topic}.", topic);
                return;
            }

            var propertyWriter = _propertyWriter;
            if (propertyWriter is null)
            {
                return;
            }

            // Extract timestamps
            var receivedTimestamp = DateTimeOffset.UtcNow;
            var sourceTimestamp = MqttHelper.ExtractSourceTimestamp(
                e.ApplicationMessage.UserProperties,
                _configuration.SourceTimestampPropertyName,
                _configuration.SourceTimestampDeserializer) ?? receivedTimestamp;

            // Static delegate and value-tuple state keep the message hot path allocation-free. The
            // lease lock is not held while SetValueFromSource invokes interceptors or user code.
            propertyWriter.Write(
                (propertyReference, value, source: this, client, transportOwnership, sourceTimestamp, receivedTimestamp, topic),
                static state =>
                {
                    if (!state.transportOwnership.TryAcquireCommit())
                    {
                        return;
                    }

                    try
                    {
                        if (ReferenceEquals(state.source._client, state.client))
                        {
                            state.propertyReference.SetValueFromSource(
                                state.source,
                                state.sourceTimestamp,
                                state.receivedTimestamp,
                                state.value);
                        }
                    }
                    catch (ValidationException exception)
                    {
                        state.source._logger.LogWarning(
                            "Rejected value for topic {Topic}: {Reason}", state.topic, exception.Message.Trim());
                    }
                    finally
                    {
                        state.transportOwnership.ReleaseCommit();
                    }
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to handle MQTT message for topic {Topic}.", topic);
        }
    }

    private Task OnDisconnectedAsync(MqttClientDisconnectedEventArgs e)
    {
        if (Interlocked.CompareExchange(ref _disposed, 0, 0) == 1)
        {
            return Task.CompletedTask;
        }

        _logger.LogWarning(e.Exception, "MQTT client disconnected. Reason: {Reason}.", e.Reason);

        // The callback can arrive after the monitor has already reconnected this client. Let the
        // monitor confirm the loss before it marks the source down and starts buffering.
        _connectionMonitor?.SignalReconnectNeeded();

        return Task.CompletedTask;
    }

    private async Task OnReconnectedAsync(CancellationToken cancellationToken)
    {
        await SubscribeToPropertiesAsync(cancellationToken).ConfigureAwait(false);
        if (_propertyWriter is not null)
        {
            await _propertyWriter.LoadInitialStateAndResumeAsync(cancellationToken).ConfigureAwait(false);
        }

        // Last, because the connection monitor treats a throw from anywhere above as a failed
        // reconnect: a client that could not resubscribe is not serving anything.
        Metrics.MarkOperational();
    }

    /// <inheritdoc />
    async Task IFaultInjectable.InjectFaultAsync(FaultType faultType, CancellationToken cancellationToken)
    {
        switch (faultType)
        {
            case FaultType.Kill:
                await ForceKillCurrentAttemptAsync().ConfigureAwait(false);
                break;

            case FaultType.Disconnect:
                var client = _client;
                if (client is not null && client.IsConnected)
                {
                    await client.DisconnectAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                }
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(faultType), faultType, null);
        }
    }

    private MqttClientOptions GetClientOptions()
    {
        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(_configuration.BrokerHost, _configuration.BrokerPort)
            .WithClientId(_configuration.ClientId)
            .WithCleanSession(_configuration.CleanSession)
            .WithKeepAlivePeriod(_configuration.KeepAliveInterval)
            .WithTimeout(_configuration.ConnectTimeout);

        if (_configuration.UseTls)
        {
            options.WithTlsOptions(o => o.UseTls());
        }

        if (_configuration.Username is not null)
        {
            options.WithCredentials(_configuration.Username, _configuration.Password);
        }

        var clientOptions = options.Build();
#if USE_LOCAL_MQTTNET
        clientOptions.AcknowledgeQoS1OnReceive = true;
#endif
        return clientOptions;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await StopAsync(CancellationToken.None).ConfigureAwait(false);

        await DisposeMqttConnectionAsync(
            _client,
            _connectionMonitor,
            _applicationMessageHandler,
            _transportOwnership,
            clearPropertyWriter: true).ConfigureAwait(false);

        _ownership.Dispose();
        _topicToProperty.Clear();
        _propertyToTopic.Clear();

        Dispose();
    }

    // Test seam for an interleaving with no externally observable synchronization point: the instant
    // the commit drain releases a teardown. Always null in production; the tests sample ordering
    // from it.
    internal Action? AfterTransportCommitDrain { get; set; }
}
