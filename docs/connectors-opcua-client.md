# OPC UA Client

> Part of the [OPC UA integration](connectors-opcua.md). See also: [Server](connectors-opcua-server.md) | [Mapping Guide](connectors-opcua-mapping.md)

Connect to an OPC UA server to synchronize C# objects with OPC UA nodes. The client automatically establishes connections, subscribes to node changes, and synchronizes values bidirectionally.

## Setup

```csharp
[InterceptorSubject]
public partial class Machine
{
    [Path("opc", "Temperature")]
    public partial decimal Temperature { get; set; }

    [Path("opc", "Speed")]
    public partial decimal Speed { get; set; }
}

builder.Services.AddSingleton(machine);
builder.Services.AddOpcUaSubjectClientSource<Machine>(
    serverUrl: "opc.tcp://plc.factory.com:4840",
    connectorName: "opc",
    rootPath: ["MyMachine"]);

// ...
var host = builder.Build();
await host.StartAsync();
Console.WriteLine(machine.Temperature); // Read property which is synchronized with OPC UA server
machine.Speed = 100; // Writes to OPC UA server
```

For multiple client sources, use `AddKeyedOpcUaSubjectClientSource` with a name and resolve via `[FromKeyedServices("name")]` (see [Diagnostics](#diagnostics)).

**Parameters:**
- `serverUrl` - The OPC UA server endpoint (e.g., `"opc.tcp://localhost:4840"`)
- `connectorName` - The connector name used to match `[Path]` attributes (e.g., `"opc"` matches `[Path("opc", "Temperature")]`)
- `rootPath` - Optional path segments to the root node to start browsing from under the Objects folder (e.g., `["MyMachine"]`). While the server does not return this node the connect fails and is retried.

Two DI overloads are available: the simple generic shown above and a full configuration overload (shown below).

## Resolving the Client Source

After registration, resolve `IOpcUaSubjectClientSource` to access diagnostics, the underlying session, and node ID lookups.

**DI (unnamed registration):**

```csharp
var source = serviceProvider.GetRequiredService<IOpcUaSubjectClientSource>();
```

**DI (keyed registration):**

```csharp
var source = serviceProvider.GetRequiredKeyedService<IOpcUaSubjectClientSource>("server1");
```

**From a property reference** (useful deep in business code where you hold a `PropertyReference` but not the DI container):

```csharp
if (property.TryGetSource(out var subjectSource) &&
    subjectSource is IOpcUaSubjectClientSource source)
{
    // use source.Diagnostics, source.CurrentSession, etc.
}
```

For direct instantiation (without DI), `CreateOpcUaClientSource` returns `IOpcUaSubjectClientSource` directly.

## Configuration

For advanced scenarios, use the full configuration API to customize connection behavior, subscription settings, and dynamic property discovery.

```csharp
builder.Services.AddOpcUaSubjectClientSource(
    subjectSelector: sp => sp.GetRequiredService<MyRoot>(),
    configurationProvider: sp => new OpcUaClientConfiguration
    {
        ServerUrl = "opc.tcp://localhost:4840",
        TypeResolver = new OpcUaTypeResolver(logger),
        ValueConverter = new OpcUaValueConverter(),
        SubjectFactory = new OpcUaSubjectFactory(DefaultSubjectFactory.Instance),

        // Optional
        RootPath = ["Machines"],
        DefaultNamespaceUri = "http://factory.com/machines",
        ApplicationName = "MyOpcUaClient",
        ReconnectInterval = TimeSpan.FromSeconds(5),

        // Subscription settings (null = use OPC UA library defaults)
        DefaultSamplingInterval = 0,      // 0 = exception-based (immediate), null = server decides
        DefaultPublishingInterval = 100,
        DefaultQueueSize = 10,
        MaxItemsPerSubscription = 1000,

        // Data change filter (null = use OPC UA library defaults)
        DefaultDataChangeTrigger = null,  // StatusValue (report on value change)
        DefaultDeadbandType = null,       // None (report all changes)
        DefaultDeadbandValue = null,      // 0.0

        // Performance tuning
        BufferTime = TimeSpan.FromMilliseconds(10),
        RetryTime = TimeSpan.FromSeconds(10)   // delay between reconnect attempts
    });
```

**Dynamic Property Discovery:**

```csharp
ShouldAddDynamicProperty = async (node, ct) =>
{
    return node.BrowseName.Name.StartsWith("Sensor");
}
```

**Dynamic Attribute Discovery:**

When loading variable nodes, any child reached by a hierarchical reference to a Variable node, typically HasProperty, that is not found in the C# model can be added as a dynamic attribute:

```csharp
ShouldAddDynamicAttribute = async (node, ct) =>
{
    // Add standard OPC UA metadata attributes dynamically
    return node.BrowseName.Name is "EURange" or "EngineeringUnits";
}
```

By default, all unknown attributes are added. Set to `null` to disable dynamic attribute discovery.

### Configuration Reference

Beyond the settings shown above, the following properties are available on `OpcUaClientConfiguration`:

**Connection & Session:**

| Property | Default | Description |
|----------|---------|-------------|
| `ApplicationName` | "Namotion.Interceptor.Client" | Application name for identification and certificate generation |
| `MinimumSecurityMode` | None | Minimum security mode of the endpoint: `None`, `Sign` or `SignAndEncrypt` (see [Transport Security](#transport-security)) |
| `AutoAcceptUntrustedCertificates` | false | Accept server certificates that are not in the trusted store |
| `AutoCreateApplicationCertificate` | true | Create a self-signed client certificate for secured connections, and replace it once it has expired or no longer matches the application URI |
| `ApplicationUri` | null | Application URI the client certificate carries (derived from host and application name when null) |
| `ApplicationCertificateLifetimeInMonths` | 12 | Lifetime of a certificate the client creates, at least 1 |
| `CreateUserIdentity` | null | Async factory for user credentials (see [Authentication](#authentication)) |
| `CertificateStoreBasePath` | "pki" | Base directory for certificate stores |
| `SessionFactory` | null | Custom session factory (uses `DefaultSessionFactory` when null) |
| `TelemetryContext` | NullTelemetryContext | Telemetry integration for logging and diagnostics |
| `Mapper` | OpcUaCompositeMapper | `IReversePropertyMapper<OpcUaPropertyMapping, OpcUaLookupKey>` that maps C# properties to OPC UA nodes (see [Mapping Guide](connectors-opcua-mapping.md)) |

**Subscription Tuning:**

| Property | Default | Description |
|----------|---------|-------------|
| `DefaultPublishingInterval` | 0 | Publishing interval in ms (0 = server default) |
| `SubscriptionKeepAliveCount` | 10 | Keep-alive count for subscriptions |
| `SubscriptionLifetimeCount` | 100 | Lifetime count (must be >= 3x keep-alive count) |
| `SubscriptionPriority` | 0 | Subscription priority (0 = server default) |
| `SubscriptionMaxNotificationsPerPublish` | 0 | Max notifications per publish (0 = server default) |
| `MinPublishRequestCount` | 3 | Minimum outstanding publish requests |
| `SubscriptionSequentialPublishing` | false | Order messages across properties, at a throughput cost ([Thread Safety](#thread-safety)) |

**Polling Fallback:**

| Property | Default | Description |
|----------|---------|-------------|
| `EnablePollingFallback` | true | Fall back to polling when subscriptions fail |
| `PollingInterval` | 1s | Polling interval (min 100ms) |
| `PollingBatchSize` | 100 | Items per polling read batch |
| `PollingDisposalTimeout` | 10s | Timeout for polling cleanup during disposal |
| `PollingCircuitBreakerThreshold` | 5 | Consecutive failures before circuit breaker opens |
| `PollingCircuitBreakerCooldown` | 30s | Cooldown after circuit breaker opens |

**Read After Write:**

| Property | Default | Description |
|----------|---------|-------------|
| `EnableReadAfterWrite` | true | Schedule reads after writes for non-exception-based items |
| `ReadAfterWriteBuffer` | 50ms | Buffer added to revised interval before read-back |

**Browsing:**

| Property | Default | Description |
|----------|---------|-------------|
| `MaxReferencesPerNode` | 0 | Max references per browse request (0 = server default) |
| `MaxBrowseContinuationRounds` | 100 | Max BrowseNext rounds per browse, where one round drains every continuation point pending at that time. Must be positive |
| `MaxAttributeTraversalDepth` | 100 | Max attribute levels (attributes of attributes) walked per load. Must be positive |

Both limits are backstops against a server that never stops handing out work. A node still paginating when `MaxBrowseContinuationRounds` is reached is left out with a warning, so its properties keep their current values and are not monitored. On a node of the `RootPath` the connect fails instead. When `MaxAttributeTraversalDepth` is reached, the attributes still pending for the next level are left out with a warning, while everything matched on earlier levels stays monitored. A later load reaches the same limits and leaves out the same nodes, so raise the limit when the warning appears for a node that the server does finish. A larger `MaxReferencesPerNode` also lowers the number of rounds, as far as the server allows larger pages. A value of zero or less on either fails configuration validation with an `ArgumentException`.

## Security

### Transport Security

```csharp
var config = new OpcUaClientConfiguration
{
    ServerUrl = "opc.tcp://plc.factory.com:4840",
    MinimumSecurityMode = MessageSecurityMode.SignAndEncrypt, // connect only to an encrypted endpoint
    // ... other settings
};
```

With `MinimumSecurityMode = None`, the default, the client prefers an unsecured endpoint and uses a secured one only when the server offers nothing else; `Sign` requires signing and `SignAndEncrypt` encryption. Among secured endpoints it picks the most secure one with a supported policy (Basic256Sha256, Aes128_Sha256_RsaOaep or Aes256_Sha256_RsaPss with the default RSA certificate). If none qualifies, connecting fails and the error lists the server's endpoints.

#### Certificate Stores

The client and the [server](connectors-opcua-server.md#certificates) use these folders under `CertificateStoreBasePath`:

| Folder | Content |
|---|---|
| `own` | Certificate in `certs/{name}.der`, private key in `private/{name}.pfx` or `.pem`, same base name |
| `trusted/certs` | Trusted peer certificates, and the root authority certificate of a CA-issued peer |
| `issuer/certs` | Issuing authorities of a CA-issued certificate, own or peer; without them its chain is incomplete |
| `rejected/certs` | Untrusted peer certificates |

Both default to `pki`, so a client and a server in one process share their stores: a certificate trusted for one is trusted for the other, and the server's `CleanCertificateStore` deletes the client's certificate. Give each its own base path. Processes sharing a store need different application names or certificates that are never replaced.

#### Client Certificate

Only secured connections need one. With `AutoCreateApplicationCertificate = true`, the default, the client creates a self-signed certificate on its first secured connect; otherwise a missing certificate fails the connection. A provisioned certificate must carry the application URI `urn:{host name}:Namotion.Interceptor:{ApplicationName}` or the value of `ApplicationUri`, and should have the subject `CN={ApplicationName}, O=Namotion`. A password-protected key needs a `CertificatePasswordProvider` (see [Custom Application Configuration](#custom-application-configuration)).

The default application URI contains the host name, so after a rename, such as a recreated container, the stored certificate no longer matches. A self-signed one is then replaced, as described below, and the server has to trust the new one; any other fails every connect. Set `ApplicationUri` where the host name can change.

#### Certificate Expiry

When the client or the server loads its certificate:

- within 30 days of expiry, it logs a warning;
- an expired self-signed certificate, created or provisioned, is replaced with a warning, and peers have to trust the new one;
- so is a self-signed certificate that does not carry the application URI or, for the server, does not cover the host of `BaseAddress`;
- a CA-issued certificate, any certificate while automatic creation is off, and one an override provides (see [Custom Application Configuration](#custom-application-configuration)) are never replaced.

The client loads it each time it creates a secured session itself, on the initial connect and on manual reconnects (see [Connection Loss Recovery](#connection-loss-recovery)). A session that outlives the certificate fails once the server rejects it, and the next connect replaces it.

#### Trust

With `AutoAcceptUntrustedCertificates = false`, the default, an unknown server certificate is rejected and written to `rejected/certs`; move it to `trusted/certs`, or provision it there. The check runs on secured connections, and on unsecured ones before a login is encrypted: always for username and certificate logins, and for anonymous logins when the server's anonymous token policy names a security policy. The server trusts the client certificate the same way through its own stores.

#### Errors

A failed connection attempt, including a failed certificate load, is reported in `Diagnostics.LastError` (see [Diagnostics](#diagnostics)) and retried. Certificate errors name the certificate at fault and the folder or option that resolves it.

### Authentication

By default, the client connects with anonymous authentication. Use `CreateUserIdentity` to provide credentials:

```csharp
var config = new OpcUaClientConfiguration
{
    ServerUrl = "opc.tcp://plc.factory.com:4840",
    CreateUserIdentity = _ => Task.FromResult(new UserIdentity("user", "password")),
    // ... other settings
};
```

For credentials from a secret manager or vault:

```csharp
var config = new OpcUaClientConfiguration
{
    ServerUrl = "opc.tcp://plc.factory.com:4840",
    CreateUserIdentity = async cancellationToken =>
    {
        var secret = await vault.GetSecretAsync("opcua-credentials", cancellationToken);
        return new UserIdentity(secret.Username, secret.Password);
    },
    // ... other settings
};
```

For certificate-based authentication:

```csharp
CreateUserIdentity = _ =>
{
    var certificate = X509Certificate2.CreateFromPemFile("client.pem", "client.key");
    return Task.FromResult(new UserIdentity(certificate));
}
```

### Custom Application Configuration

Override `CreateApplicationInstanceAsync()` in a derived configuration class for full control over OPC UA application settings (certificates, transport quotas, security policies):

```csharp
using System.Text;
using Namotion.Interceptor.OpcUa.Client;
using Opc.Ua;
using Opc.Ua.Configuration;

public class MyOpcUaClientConfiguration : OpcUaClientConfiguration
{
    public required string CertificatePassword { get; init; }

    public override async Task<ApplicationInstance> CreateApplicationInstanceAsync()
    {
        var application = await base.CreateApplicationInstanceAsync();

        // Customize the application configuration
        var config = application.ApplicationConfiguration;
        config.SecurityConfiguration.RejectSHA1SignedCertificates = true;
        config.SecurityConfiguration.CertificatePasswordProvider = new CertificatePasswordProvider(Encoding.UTF8.GetBytes(CertificatePassword));
        config.TransportQuotas.MaxMessageSize = 64_000_000;

        // Changed security settings take effect only through UpdateAsync.
        await config.CertificateValidator.UpdateAsync(config);

        return application;
    }
}
```

A certificate the override sets on `SecurityConfiguration.ApplicationCertificate.Certificate` with its private key, for example from a hardware security module, is used as is and never validated or replaced. So is one that `UpdateAsync` loads with its key from another store type, such as the Windows certificate store.

## Monitoring & Subscriptions

### Sampling vs Exception-Based Monitoring

OPC UA supports two monitoring modes for value changes:

**Sampling-based** (`SamplingInterval > 0`): The server checks the value at fixed intervals and reports if it changed since the last sample. Fast changes that occur between samples may be missed.

**Exception-based** (`SamplingInterval = 0`): The server reports immediately whenever the value changes. This requires the server to support exception-based monitoring (indicated by `MinimumSamplingInterval = 0` on the node).

**When to use exception-based monitoring:**
- Discrete variables (boolean flags, state indicators) where you need to catch every transition
- Handshake patterns (client writes `true`, PLC sets back to `false`)
- Any value where missing a transition would cause system failures

```csharp
// Request exception-based monitoring for a discrete variable
[OpcUaNode("StartCommand", SamplingInterval = 0)]
public partial bool StartCommand { get; set; }
```

**Note:** Even with `SamplingInterval = 0`, the server may revise this based on its capabilities. Check the server's `RevisedSamplingInterval` to verify exception-based monitoring is active.

### Discrete vs Analog Variables

Industrial automation distinguishes between two types of variables:

| Type | Characteristics | Examples | OPC UA Monitoring |
|------|-----------------|----------|-------------------|
| **Analog** | Continuous values, gradual changes, sampling is fine | Temperature, pressure, speed | Sampling-based (`SamplingInterval > 0`) with optional deadband |
| **Discrete** | Binary on/off, every transition matters | Handshake flags, command triggers, state indicators | Exception-based (`SamplingInterval = 0`) |

For **discrete variables**, missing a transition can cause system failures. A classic example is the handshake pattern: client writes `1`, PLC acknowledges by writing `0`. If sampling misses the `1->0` transition (because both samples see `0`), the client never knows the PLC acknowledged.

OPC UA's sampling-based monitoring compares each sample against the *previous sample*, not against what the client knows. When a value changes faster than the sampling rate (e.g., `0->1->0` between samples), the server sees `0` at both sample points and reports no change.

```
Sampling-based (SamplingInterval = 100ms):
t=0ms:   Sample value=0, baseline=0 -> no change reported
t=50ms:  Client writes 1 -> value=1 (no sample happens)
t=60ms:  PLC writes 0 -> value=0 (no sample happens)
t=100ms: Sample value=0, baseline=0 -> no change reported
```

This is spec-compliant behavior per [OPC UA Part 4](https://reference.opcfoundation.org/Core/Part4/v104/docs/5.12.1.2), not a bug.

### Data Change Filters

Control which value changes generate notifications:

| Trigger | Reports when... |
|---------|-----------------|
| `Status` | Status code changes |
| `StatusValue` | Status or value changes (default) |
| `StatusValueTimestamp` | Status, value, or timestamp changes |

| Deadband Type | Filters out... |
|---------------|----------------|
| `None` | Nothing - reports all changes (default) |
| `Absolute` | Changes smaller than the absolute threshold |
| `Percent` | Changes smaller than the percentage of range |

```csharp
// Analog sensor - only report changes > 0.5 units
[OpcUaNode("Temperature",
    DeadbandType = DeadbandType.Absolute,
    DeadbandValue = 0.5)]
public partial double Temperature { get; set; }
```

### Read After Write Fallback

When a server doesn't support exception-based monitoring, the library provides an automatic read-after-write fallback.

**Solution hierarchy:**
1. **Best: Exception-based monitoring** (`SamplingInterval = 0`) - Server reports every change immediately
2. **Fallback: Read-after-write** - When the server revises `SamplingInterval = 0` to non-zero, automatically read values after writes

The library automatically detects when `SamplingInterval = 0` was revised to a non-zero value (common with legacy PLCs or servers that don't support exception-based monitoring). For these properties, after a successful write, it schedules a read-back to catch server-side changes that sampling would miss.

```csharp
// Mark as discrete variable - request exception-based monitoring
[OpcUaNode("CommandTrigger", SamplingInterval = 0)]
public partial bool CommandTrigger { get; set; }
```

**Configuration:**
```csharp
var config = new OpcUaClientConfiguration
{
    // Enable/disable read-after-write fallback (default: true)
    EnableReadAfterWrite = true,

    // Buffer added to revised interval before reading back (default: 50ms)
    ReadAfterWriteBuffer = TimeSpan.FromMilliseconds(50)
};
```

**Behavior:**
- Only triggers for properties where `SamplingInterval = 0` was revised to > 0
- Multiple rapid writes are coalesced into a single read
- Reads are batched for efficiency
- A read value is skipped when the property already holds a value with the same or a newer source timestamp, checked and applied atomically with the notifications of the property's current subscription
- Circuit breaker prevents repeated failures from overwhelming the server
- Logged when activated so you can verify which properties need this fallback

**Limitations:**
If the server's minimum sampling rate is slower than the value changes, no client-side workaround can help. In that case, consider:
- Configuring the OPC UA server to support faster sampling or exception-based monitoring
- Changing the PLC code to use a counter-based pattern instead of boolean handshakes
- Using OPC UA Methods for command/response patterns (requires PLC support)

### Subscription Configuration

Configure monitored item behavior at global or per-property level:

| Setting | Default | Description |
|---------|---------|-------------|
| `DefaultSamplingInterval` | null | Sampling interval in ms (null = server decides, 0 = exception-based) |
| `DefaultQueueSize` | null | Values to buffer (null = library default of 1) |
| `DefaultDiscardOldest` | null | Discard oldest when queue full (null = library default of true) |
| `DefaultDataChangeTrigger` | null | When to report changes (null = StatusValue) |
| `DefaultDeadbandType` | null | Deadband filter type (null = None) |
| `DefaultDeadbandValue` | null | Deadband threshold (null = 0.0) |

All settings can be overridden per-property using `[OpcUaNode]` attribute.

## Resilience

### Write Retry Queue During Disconnection

Write retry queue behavior (ring buffer, reconcile by commit order when the connection loop restarts) is provided by `SubjectSourceBase`. See [Connectors: Write Retry Queue](connectors.md#write-retry-queue). Configure via `WriteRetryQueueSize`:

```csharp
builder.Services.AddOpcUaSubjectClientSource(
    subjectSelector: sp => sp.GetRequiredService<Machine>(),
    configurationProvider: sp => new OpcUaClientConfiguration
    {
        ServerUrl = "opc.tcp://plc.factory.com:4840",
        WriteRetryQueueSize = 1000 // Buffer up to 1000 writes (default, 0 to disable)
    });

// Writes are automatically queued during disconnection
machine.Speed = 100; // Queued if disconnected, written immediately if connected
```

`Diagnostics.OutboundRetries` reports this queue: `Depth` is what is parked right now, `Capacity` echoes `WriteRetryQueueSize`, and `TotalDropped` counts capacity eviction, failed or terminally unconfirmed writes, and owned connect-window writes that cannot be retained since `StartTime`. A capacity of 0 retains nothing but still counts those owned writes. Writes made before the source claims their property remain unattributable; see [Known Limitations](connectors.md#known-limitations).

### Polling Fallback for Unsupported Nodes

The library automatically falls back to periodic polling when OPC UA nodes don't support subscriptions. This ensures all properties remain synchronized even with legacy servers or special node types.

```csharp
builder.Services.AddOpcUaSubjectClientSource(
    subjectSelector: sp => sp.GetRequiredService<Machine>(),
    configurationProvider: sp => new OpcUaClientConfiguration
    {
        ServerUrl = "opc.tcp://plc.factory.com:4840",
        EnablePollingFallback = true, // Default
        PollingInterval = TimeSpan.FromSeconds(1), // Default: 1 second
        PollingBatchSize = 100 // Default: 100 items per batch
    });
```

**Automatic behavior:**
- Nodes automatically switch to polling when subscriptions fail
- Batched reads for efficiency (reduces network overhead)
- Same value change detection as subscriptions (only updates on actual changes)
- No configuration required - works out of the box

### Auto-Healing of Failed Monitored Items

The library retries failed subscription items that may succeed later (for example when server resources free up), bounded so a persistently failing item escalates rather than retrying forever.

```csharp
builder.Services.AddOpcUaSubjectClientSource(
    subjectSelector: sp => sp.GetRequiredService<Machine>(),
    configurationProvider: sp => new OpcUaClientConfiguration
    {
        ServerUrl = "opc.tcp://plc.factory.com:4840",
        SubscriptionHealthCheckInterval = TimeSpan.FromSeconds(5) // Default: 5 seconds
    });
```

**Retry and escalation logic:**
- Retries transient errors (for example `BadTooManyMonitoredItems`, `BadOutOfService`) for up to three consecutive health checks (roughly 15 seconds at the default interval), so a genuinely transient failure recovers on its own.
- If an item keeps failing past that bound and `EnablePollingFallback` is enabled (the default), it escalates to polling rather than retrying the subscription forever.
- With polling disabled there is nothing better to escalate to, so the item keeps being retried and recovers on its own once the node returns; it is never dropped.
- Nodes that do not support subscriptions (`BadNotSupported`, `BadMonitoredItemFilterUnsupported`) fall back to polling immediately when enabled.
- An item that cannot be created because the server does not know its node (`BadNodeIdUnknown`) is not escalated, because polling cannot read it either. It stays subscribed and is retried until the server has the node.
- The same applies when the server reports `BadNodeIdUnknown` for a subscribed node, for example because it deleted the node: the property keeps its last value, and the item is deleted and created again once the server has the node. A server that deletes a node without reporting it goes unnoticed until the next reconnect that creates new subscriptions.
- While unknown nodes are the only failures of a subscription, it is retried at doubling gaps of up to 60 health checks (five minutes at the default interval). The gaps start over when a node recovers or another one becomes unknown.
- Skips permanent design-time errors (`BadAttributeIdInvalid`, `BadIndexRangeInvalid`).
- A request to create monitored items that fails as a whole, for example with a timeout, fails the connect instead. It is retried with a new session until it succeeds, because without the items the client would stay connected and receive nothing.
- Reconnect re-attempts a real subscription for every item, so escalation to polling is not permanent.
- Health checks run at configurable intervals (minimum: 1 second, default: 5 seconds).

**Configuration validation:**
- `SubscriptionHealthCheckInterval` minimum of 1 second enforced
- `PollingInterval` minimum of 100 milliseconds enforced
- Fail-fast with clear error messages on invalid configuration

### Responses for a Different Request

The client detects when one of its own writes or value reads receives the response to a different request of this client: the request handle the server echoes must match the one the request was sent with, and a response of another service type counts as a mismatch too. This is a detection, not a complete defense: a misdelivered fault, or a response from a server that does not echo request handles (it answers with zero, which the client accepts), cannot be told apart from a genuine one. On a detected mismatch nothing from that response is applied. A write fails and its changes are retried like any other failed write, and a read fails like any other failed read. Because the received response belonged to another request, possibly one carrying subscription notifications, the client also schedules a full state read on the next health check with a healthy session. Repeated mismatches coalesce into one read, at most once every 30 seconds.

### Connection Loss Recovery

The client handles connection loss through two cooperating mechanisms: the OPC UA SDK's built-in `SessionReconnectHandler` (automatic) and a health check loop that performs manual reconnection when the SDK handler fails or is insufficient.

**All reconnection paths reload the server state** with a full read, so server-to-client values are eventually consistent. The client never relies solely on subscription notifications for state synchronization after a reconnection. None of the reconnection flows below reconciles queued client-to-server writes, see **Eventual consistency for writes** below.

#### Reconnection Flows

**Flow A: SDK reconnection with a new session**

When the connection drops, the OPC UA SDK's `SessionReconnectHandler` attempts to reconnect automatically. It first tries to reactivate the existing session, which leads to Flow B; on connection errors it keeps retrying that until its estimate of the session timeout runs out. When reactivation fails, it creates a new session and carries the client's subscriptions over, by transfer or by creating them fresh. If the session or a subscription cannot be created, the whole attempt fails and the handler retries.

A transfer needs the server to still hold the subscription, which it does only until the subscription's lifetime expires without publish requests. A server built on the OPC Foundation SDK also transfers an anonymous user's subscriptions only over a signed channel, so with security off it refuses the transfer and the SDK recreates them. With this client's defaults, stall detection (`MaxReconnectDuration`, 30 s) resets the SDK handler long before its session timeout estimate (120 s) runs out, so after a plain network partition the new-session path is reached only when reactivation fails with a status the handler does not retry, such as `BadSessionIdInvalid` after a server restart.

1. Keep-alive detects dead connection and triggers the SDK reconnect handler
2. SDK creates a new session, transfers the subscriptions the server still holds via `TransferSubscriptions` and recreates the others
3. `OnReconnectComplete` accepts the new session and sets a `NeedsFullStateSync` flag
4. The health check loop detects the flag on the next iteration:
   - Starts buffering incoming subscription notifications
   - Reads ALL property values from the server
   - Applies server values, replays the buffer, resumes normal operation
5. Full consistency is restored

**Flow B: SDK reconnection returns a preserved or unusable session**

If the SDK handler reactivates the existing session and returns the same session object ("preserved session"), returns no session, or returns a new session without subscriptions (which happens when the client had none), the client abandons the session entirely:

1. `OnReconnectComplete` calls `AbandonCurrentSession()` (session nulled, transport killed, and incoming notifications buffered so stale values from the abandoned subscription are not applied during the gap before manual reconnection)
2. The health check loop detects the dead session and triggers manual reconnection
3. Manual reconnection creates a fresh session, new subscriptions, and performs a full state read
4. Full consistency is restored

Preserved sessions are always abandoned because subscriptions may have been silently deleted by the server (subscription lifetime expired during the disconnect period), leaving no mechanism for future data change notifications.

**Flow C: No SDK handler active (session dead without reconnection in progress)**

If the session dies without the SDK handler being active (e.g., after `KillAsync`, `ClearSessionAsync`, or a previous failed reconnection):

1. The health check loop detects the dead session
2. Triggers manual reconnection: fresh session, new subscriptions, full state read
3. Full consistency is restored

In every flow, the connector's own value reads and writes still in flight on a session that is abandoned, replaced or cleared are canceled instead of waiting for `OperationTimeout`. A canceled write fails and is parked in the write retry queue. Other calls on the session, including calls made through `CurrentSession`, are not canceled this way and can wait until `OperationTimeout`.

#### Stall Detection

When the SDK's reconnection handler gets stuck (e.g., server never responds), the client automatically detects the stall and forces a reconnection reset. Configure via `MaxReconnectDuration` (default: 30 seconds). If the SDK reconnection hasn't succeeded within this duration, a full session reset and manual reconnection is triggered.

#### Consistency Guarantees and Trade-offs

**Guarantee**: After any reconnection completes, all client property values will match the server's current state. The full state read (buffer + read all values + replay + resume pattern) ensures no property is left stale, regardless of what happened to subscription notifications during the disconnect.

**Trade-off: brief stale data window after SDK reconnection (Flow A)**

Between the SDK's `OnReconnectComplete` (step 3) and the health check's full state read (step 4), there is a window of up to one health check interval (~5 seconds by default) where:

- Subscription notifications after the reconnect may apply partially (some notifications may have been lost due to server-side queue overflow or subscription lifetime expiration)
- Property values may temporarily reflect incomplete state

This window is bounded and self-correcting: the health check's full state read overwrites all values with the server's current state. For most industrial applications, this brief window is acceptable. If tighter consistency is required, reduce `SubscriptionHealthCheckInterval`.

**Eventual consistency for writes**: Client-to-server writes during disconnection are buffered in the write retry queue (see above). The queue is reconciled only when the source restarts its connection loop, which for this client happens when the initial connection or initial load fails, not on a connection loss after startup: after loading the server's current state, each queued change is sent unless a later local write superseded it, so a write that already committed is not discarded by the reload. None of the reconnection flows above runs this reconcile. They reload the state, and queued writes stay in the retry queue until a local write to any property this source owns flushes it, or the connection loop restarts, see [Connectors: Known Limitations](connectors.md#known-limitations). Combined with the full state read for server-to-client values, writes are eventually consistent in both directions once one of those happens.

### Resilience Configuration

For 24/7 production use, the default configuration provides robust resilience:

| Setting | Default | Description |
|---------|---------|-------------|
| `KeepAliveInterval` | 5s | How quickly disconnections are detected |
| `ReconnectInterval` | 5s | Time between SDK reconnection attempts |
| `ReconnectHandlerTimeout` | 60s | Max time the reconnect handler attempts before giving up |
| `MaxReconnectDuration` | 30s | Max time for SDK reconnection before forcing manual reset |
| `SessionTimeout` | 120s | Server-side session lifetime (should be > OperationTimeout) |
| `OperationTimeout` | 30s | Timeout for individual OPC UA operations |
| `SubscriptionHealthCheckInterval` | 5s | Interval for health checks and post-reconnection state sync |
| `WriteRetryQueueSize` | 1000 | Updates buffered during disconnection |
| `SessionDisposalTimeout` | 5s | Max wait for graceful session close |
| `SubscriptionSequentialPublishing` | false | Order messages across properties, at a throughput cost (see Thread Safety) |

Final outbound delivery on stop shares the internal five-second safety bound described in [Flushing On Stop](connectors.md#flushing-on-stop). It cannot be configured per connector.

## Extensibility

For custom type conversions (used by both client and server), see [Custom Value Converter](connectors-opcua.md#custom-value-converter).

### Custom Type Resolver

Extend `OpcUaTypeResolver` to customize how the client infers C# types from OPC UA node metadata during dynamic property discovery. This is useful when you want specific OPC UA nodes to map to custom C# classes.

The resolver reads the address space in batches, so it has one seam per decision, and each per-node seam takes a context carrying the session, the node and its resolved `NodeId`. The context types are in the namespace `Namotion.Interceptor.OpcUa.Client.Loading`. `ResolveObjectNodeTypeAsync` classifies one Object node from the children the loader already browsed. `ResolveVariableNodeTypeAsync` types one Variable node from its already-read DataType and ValueRank attributes. Both are where a rule based on the browse name belongs. `TryMapBuiltInType` maps one OPC UA built-in type for every node at once. Overriding `ResolveVariableNodeTypesAsync` itself replaces the batched read, which is only worth doing when the types come from somewhere other than the server.

```csharp
public class CustomTypeResolver : OpcUaTypeResolver
{
    public CustomTypeResolver(ILogger logger)
        : base(logger)
    {
    }

    public override Task<Type> ResolveObjectNodeTypeAsync(
        OpcUaObjectNodeContext node, CancellationToken cancellationToken)
    {
        if (node.Node.BrowseName.Name.StartsWith("CustomDevice"))
        {
            return Task.FromResult(typeof(MyCustomDevice));
        }

        return base.ResolveObjectNodeTypeAsync(node, cancellationToken);
    }

    protected override Task<Type?> ResolveVariableNodeTypeAsync(
        OpcUaVariableNodeContext node, CancellationToken cancellationToken)
    {
        if (node.Node.BrowseName.Name == "Timestamp")
        {
            return Task.FromResult<Type?>(typeof(DateTime));
        }

        return base.ResolveVariableNodeTypeAsync(node, cancellationToken);
    }

    protected override Type? TryMapBuiltInType(BuiltInType builtInType)
    {
        return builtInType == BuiltInType.ExtensionObject
            ? typeof(string)
            : base.TryMapBuiltInType(builtInType);
    }
}
```

Both per-node seams are asynchronous so an override can read the server to classify a node, and every such read costs one round-trip per node. The base object seam never reads the server; the base variable seam reads it only for a DataType that the batch has not resolved, which happens when an override passes it another one. A DataType that is not a built-in type, such as an enumeration or a structure, is resolved for the whole batch: the loader browses the supertypes of all of them together, one call per level, until it reaches the built-in types. A DataType that the server does not know, or that has no built-in type above it, only leaves out its own nodes. `ResolveVariableNodeTypeAsync` returns null when the type cannot be inferred, and the loader then skips that node. Its two attribute values have already been classified, so a bad status reaching it describes the node and null is the right answer. A status about the session, the connection or the server never reaches it: `ResolveVariableNodeTypesAsync` throws `OpcUaTransientServiceException` first, which aborts the load so the source retries it, and an override that replaces the batched read must do the same. An override that reads the server itself aborts the load by throwing `OpcUaTransientServiceException`. A `ServiceResultException` whose status is about the session, the connection or the server aborts it as well, and any other exception is logged and leaves out the node. The helpers of the SDK for one node, such as `ReadValueAsync`, also throw the node's own status as a `ServiceResultException`, so a status that can mean either, such as `BadNotConnected`, leaves out only the node. An override that has to be sure that the load is repeated throws `OpcUaTransientServiceException` itself.

The two decoration seams, `GetAttributesForDynamicProperty` and `GetAttributesForDynamicAttribute`, return the attributes stamped on a member the loader adds for a discovered node: the base `OpcUaNodeAttribute` is what makes the member addressable by the mapper and re-matches it to the same node on the next load, so an override that drops it unmaps the member. An application can override both to stamp its own attribute alongside the base one.

### Custom Subject Factory

Extend `OpcUaSubjectFactory` to control how subject instances are created when the client discovers OPC UA object nodes. This allows custom initialization logic or dependency injection when creating subjects.

```csharp
public class CustomSubjectFactory : OpcUaSubjectFactory
{
    public override async Task<IInterceptorSubject> CreateSubjectAsync(
        RegisteredSubjectProperty property, ReferenceDescription node,
        ISession session, CancellationToken ct)
    {
        if (property.Type == typeof(Machine))
        {
            var machine = new Machine(property.Subject.Context);
            machine.Name = node.BrowseName.Name;
            return machine;
        }
        return await base.CreateSubjectAsync(property, node, session, ct);
    }
}
```

## Advanced Usage

### Complex Hierarchies

The library automatically handles nested object hierarchies, traversing through properties that reference other interceptor subjects. This enables modeling complex industrial systems with multiple levels of composition.

```csharp
[InterceptorSubject]
public partial class Factory
{
    [Path("opc", "Lines")]
    public partial ProductionLine[] Lines { get; set; }
}

[InterceptorSubject]
public partial class ProductionLine
{
    [Path("opc", "Machines")]
    public partial Machine[] Machines { get; set; }
}
```

The library automatically traverses the entire hierarchy.

### Dynamic Properties

When the client discovers OPC UA nodes not defined in your C# model, they can be added as dynamic properties at runtime. Access these properties through the [registry](registry.md) after the client completes its initial load. See also [Dynamic property and attribute creation](registry.md#dynamic-property-and-attribute-creation).

```csharp
var registered = machine.TryGetRegisteredSubject();
var dynamicProperty = registered.Properties.FirstOrDefault(p => p.Name == "UnknownSensor");
if (dynamicProperty != null)
{
    var value = dynamicProperty.Reference.GetValue();
}
```

#### Type Resolution

The `OpcUaTypeResolver` maps OPC UA nodes to CLR types during dynamic discovery:

- **Object nodes** become `DynamicSubject` (named sub-properties on the parent subject).
- **Object nodes with `[numeric]` convention** (e.g., `People[0]`, `People[1]`) become `DynamicSubject[]` collections.
- **Object nodes with `[string]` convention** (e.g., `Devices[SensorA]`) become `IReadOnlyDictionary<string, DynamicSubject>` dictionaries. A child named after its container with the key in brackets carries that key, so `Items[1]` under `Items` yields the key `1`. Any other child uses its full browse name as its key, which is how this library's OPC UA server publishes a dictionary, so a key such as `Pump[1]` stays whole.
- **Variable nodes** are mapped to CLR types based on their OPC UA DataType. The resolver browses the supertypes of a DataType that is not a built-in type, so custom DataType subtypes (e.g., a server-specific `LocalizedText` variant) are correctly resolved to their base built-in type.

The classification of an Object node reads its first browsed child, and only when that child is itself an Object. The bracket convention is produced by this library's OPC UA server when exposing C# collections, while its dictionary members are named by their raw keys. Standard OPC UA servers typically use named children and are always treated as single subjects.

| OPC UA BuiltInType | CLR Type | Notes |
|---|---|---|
| Boolean, SByte, Byte, Int16, ... | bool, sbyte, byte, short, ... | Direct mapping |
| String | string | |
| DateTime | DateTime | |
| LocalizedText | LocalizedText | |
| Enumeration | int | Mapped to underlying Int32 |
| Number | double | Abstract numeric base type |
| Integer | long | Abstract signed integer |
| UInteger | ulong | Abstract unsigned integer |
| ExtensionObject | ExtensionObject | Complex structured types |
| XmlElement | string | |
| Variant, Null | (skipped) | Type cannot be determined |

Override `ResolveVariableNodeTypeAsync` on `OpcUaTypeResolver` to customize the type of specific Variable nodes, or `TryMapBuiltInType` to change one built-in type's mapping for all of them. See [Custom Type Resolver](#custom-type-resolver).

#### Subject Deduplication

When the same OPC UA node appears at multiple paths in the address space (e.g., `Identification` referenced from both `MyMachine` and `MachineryBuildingBlocks`), the client reuses the same subject instance. Reuse applies to single references as well as collection and dictionary elements: any property that resolves to the same `NodeId` during a load is bound to the existing subject, which receives a single set of monitored items. The same applies within a single browse call: if a server exposes one target through multiple reference types (e.g., both `HasComponent` and `HasProperty`), the duplicate browse references are filtered so the underlying node is processed exactly once per parent, at both the property and attribute level. A subject stands for one node only: when a server replaces a shared node at one of its paths, the next load keeps the subject for the node it finds first and gives the other property the subject of its own node.

The rule above collapses several references to one node. The opposite collision, several distinct nodes landing on the same destination in the model, is resolved the other way round: only one of them is loaded and the others are skipped with a warning. It applies in three places, all within one parent:

- Two siblings map to the same property. The node with the `NodeIdentifier` of the property's mapping wins. If both or none have it, the first in browse order wins for an Object node, and the smallest `NodeId` for a Variable node.
- Two siblings with the same browse name would both add a dynamic property. The first in browse order whose type can be determined wins, and because the added property carries the `NodeIdentifier` of its node, later loads use the same node.
- Two children of a dictionary node have browse names that convert to the same dictionary key, such as `Items[1]` and `Items[01]` for an `int` key. The first in browse order wins.

The loser is dropped before its subject is created, so nothing is staged, claimed or monitored for a node the model has no place for. A dictionary child whose key does not convert to the dictionary's key type is skipped with a warning in the same way.

Round-trip identity is preserved for the common cross-parent DAG: if the server-side C# model has a single instance reachable from two different parent paths, the client materializes one instance bound to both parent properties. The case where two properties on the **same parent** reference the same instance under different names does not round-trip because OPC UA stores the BrowseName on the target node rather than on the reference. See [connectors-opcua-server.md](connectors-opcua-server.md#subject-deduplication) for the full discussion of the server-side behavior and its limitations.

## Write Error Handling

When a batch write to the OPC UA server partially fails, the client throws an `OpcUaWriteException`. The exception distinguishes between transient failures (connectivity issues, timeouts and unknown nodes that may succeed on retry) and permanent failures (invalid node ids, type mismatches; should not be retried). The write retry queue (see [Resilience](#write-retry-queue-during-disconnection)) handles transient failures automatically during disconnection, but writes that fail while connected surface this exception.

## Diagnostics

`IOpcUaSubjectClientSource.Diagnostics` exposes a live facade of type `OpcUaClientDiagnostics`. Resolve it once and poll (see [Resolving the Client Source](#resolving-the-client-source)).

`OpcUaClientDiagnostics` derives from `SourceDiagnostics`, whose members, buffer semantics and read guarantees are described once in [Connector Diagnostics](connectors.md#connector-diagnostics). What follows is what is specific to this client.

**`IsOperational` here means the client has a live session with its subscriptions set up.** This built-in client implements liveness monitoring, but `IsOperational` is `null` before its first protocol-specific observation. It then publishes false for the whole address space browse and subscription creation, which on a large server still takes a while: the browse costs a batched call per level of the address space, and subscription creation grows with the number of monitored items. Which step raises it depends on how the session came about: the first health check tick on an initial connect, the SDK reconnect completing with a new session, and the completed state reload on a manual reconnect. It drops whenever the session is lost, killed or torn down, and whenever a connect attempt ends, so a client sitting in its retry delay reports an explicit false rather than serving.

It is not a claim that the model is in sync, and the two are not ordered against each other: the initial value read can run either side of the rise on an initial connect, and on a manual reconnect the reload always finishes first. While that read runs, `ISubjectSource.State` is `Synchronizing`, so reading it together with `IsOperational` is how a dropped network is told apart from a connected client that is still loading. See [Diagnostics and State answer different questions](connectors-monitoring.md#diagnostics-and-state-answer-different-questions).

This client measures both throughput directions, so `Throughput.IncomingPerSecond` and `Throughput.OutgoingPerSecond` are never `null` here.

This built-in client registers the `ClaimedPropertyCount` gauge, so it reports the measured number of currently owned properties, including zero.

| Member | Meaning |
|---|---|
| `IsReconnecting` | A reconnection attempt is in flight. A distinct sub-state of not being operational, not a second spelling of it. |
| `SessionId` | The current session identifier, `null` when there is no session. |
| `SubscriptionCount` | Active OPC UA subscriptions. |
| `MonitoredItemCount` | Monitored items across all subscriptions. |

`Reconnects` is the reconnection history. Every counter is monotonic since `StartTime`, so a reconnect storm is visible as `TotalAttempts` climbing without `TotalSucceeded` keeping up. `LastConnectionTime` is the exception listed first below: it is not a counter and deliberately survives the epoch reset, because it records a discrete past event rather than an amount accumulated during the run.

| Member | Meaning |
|---|---|
| `Reconnects.LastConnectionTime` | When a session was last established, `null` if never. Records a past event and survives the disconnection that follows it. |
| `Reconnects.TotalAttempts` | Attempts started. Once all in-flight attempts resolve, this equals the three below summed. |
| `Reconnects.TotalSucceeded` | Attempts that produced a usable session. |
| `Reconnects.TotalFailed` | Attempts that ended with a genuine fault, meaning an exception raised while the attempt was still live. |
| `Reconnects.TotalAbandoned` | Attempts that ended without a usable session and without a fault: a null session, a new session without subscriptions, a preserved session, a stall reset, or a cancellation from a kill or from the listen attempt being torn down, which happens both when the source stops and when the retry loop ends an attempt. |

`Polling` is `null` when the [polling fallback](#polling-fallback-for-unsupported-nodes) is off, no session has been set up yet, or the client is between connect attempts. That last case is not a startup-only condition: the block reads through the session manager and goes `null` as soon as that manager is disposed, which every way out of a connect attempt does, so it stays `null` for the whole retry delay. The totals underneath survive that and reappear at their previous values once a session exists again. Otherwise it reports:

| Member | Meaning |
|---|---|
| `Polling.ItemCount` | Items currently being polled. |
| `Polling.TotalSuccessfulReads` | Reads that succeeded. |
| `Polling.TotalFailedReads` | Reads that failed. |
| `Polling.TotalValueChanges` | Value changes detected by polling. |
| `Polling.TotalSlowPolls` | Polls whose duration exceeded the polling interval. |
| `Polling.TotalCircuitBreakerTrips` | Times the circuit breaker tripped. |
| `Polling.IsCircuitBreakerOpen` | The circuit breaker is currently open. |
| `Polling.IsRunning` | The polling loop is running. This is a sub-component's own state, not a second spelling of `IsOperational`, which describes the connector as a whole. |

`ReadAfterWrite` is `null` when [read-after-write](#read-after-write-fallback) is off, no session has been set up yet, or the client is between connect attempts, for the same reason as `Polling` above and with its totals surviving the same way. Every counter here describes a read that follows a write, and each member names its noun so a failed verification read does not read as a failed write:

| Member | Meaning |
|---|---|
| `ReadAfterWrite.PendingReads` | Verification reads currently pending. |
| `ReadAfterWrite.TotalScheduledReads` | Verification reads scheduled. |
| `ReadAfterWrite.TotalExecutedReads` | Verification reads executed. |
| `ReadAfterWrite.TotalCoalescedReads` | Scheduled reads replaced by a subsequent write. |
| `ReadAfterWrite.TotalFailedReads` | Verification reads that failed. |

The sub-block counters survive a reconnect. `PollingManager` and `ReadAfterWriteManager` are rebuilt on every connect attempt, including failed ones, but their counters are owned by the source, so they do not rebase to zero during the reconnect storm that is exactly when they matter.

For outbound retry capacity, depth, and drop accounting, including capacity 0, see [Write Retry Queue During Disconnection](#write-retry-queue-during-disconnection).

## Direct Session Access

For scenarios the connector does not cover natively (OPC UA **Methods**, **Alarms & Conditions**), `IOpcUaSubjectClientSource.CurrentSession` exposes the underlying `ISession` (see [Resolving the Client Source](#resolving-the-client-source) for how to obtain the source):

```csharp
if (source.CurrentSession is { } session)
{
    var outputs = await session.CallAsync(parentNodeId, methodId, inputArgs, cancellationToken);
}
```

**Lifecycle contract:** read `CurrentSession` immediately before each use. It may be `null` during reconnection and the instance changes after a manual reconnect (Flows B and C), an SDK reconnect with a new session (Flow A), or a stall reset. Never cache the reference. For long-running session-bound state (e.g. an A&C `Subscription`), subscribe to `CurrentSessionChanged` (below) or recreate on demand when calls fail with `BadSessionIdInvalid` / `BadSessionNotActivated`.

### Reacting to session swaps with `CurrentSessionChanged`

For consumers holding session-bound state (typically A&C subscriptions), `CurrentSessionChanged` fires on every transition (including to/from `null`). Method-call consumers usually do not need it: they re-read `CurrentSession` per call and surface a stale session as a failure on the next call. The event is for consumers that have no such inbound traffic.

```csharp
opcUaSource.CurrentSessionChanged += (_, args) =>
{
    if (args.PreviousSession is not null)
    {
        // Synchronous local cleanup only; transport may already be closed.
        DisposeMyAlarmsSubscription(args.PreviousSession);
    }

    if (args.CurrentSession is not null)
    {
        // Async work fire-and-forget so the handler returns quickly.
        var newSession = args.CurrentSession;
        _ = Task.Run(async () =>
        {
            try { await RecreateMyAlarmsSubscriptionAsync(newSession); }
            catch (Exception ex) { _logger.LogError(ex, "Failed to recreate A&C subscription"); }
        });
    }
};
```

The event fires on the connector's own thread but **outside** the reconnection lock, in transition order, so a slow handler will not stall reconnection. Use `PreviousSession` only for synchronous local cleanup (its transport may already be closed). For async work on `CurrentSession` use fire-and-forget (`_ = Task.Run(...)`) and tolerate the session being swapped again before the task completes; the next `CurrentSessionChanged` event will surface the new state. Handler exceptions are caught and logged, but per standard event semantics a throwing subscriber skips later subscribers, so isolate exceptions in your own handler if multiple must run.

## Node ID Resolution

`IOpcUaSubjectClientSource.TryGetNodeId` resolves the OPC UA `NodeId` bound to a tracked property. This is useful when making raw `ISession` calls that require a `NodeId`:

```csharp
if (source.TryGetNodeId(machine.GetPropertyReference(nameof(Machine.Temperature)), out var nodeId))
{
    // Use nodeId with source.CurrentSession for direct OPC UA operations
}
```

Returns `false` if the property is not owned by this source or has not been resolved yet (e.g. before initial connection).

## Thread Safety

The library ensures thread-safe operations across all OPC UA interactions. Property operations are synchronized via `SyncRoot` when interceptors are present, subscription callbacks use thread-safe concurrent queues, and multiple OPC UA clients can connect concurrently.

Write queue operations use `Interlocked` operations for thread-safe counter updates and flush operations are protected by semaphores to prevent concurrent flush issues.

**Update ordering:**
The SDK can deliver a subscription's notification messages out of order, for example a delayed or republished one after newer ones. The client skips a value from a message older than the last one applied to the same property, ranked by the server-assigned sequence number (logged at `Debug`). Not ranked against notifications: values that are read (initial and post-reconnect reads, polling, read-after-write) and late messages of a subscription replaced on reconnect.

`SubscriptionSequentialPublishing = true` additionally applies a subscription's messages in order across its properties, at a throughput cost. Neither orders notifications against local writes: a notification sent before the server received a local write can overwrite it or cause a transaction conflict.

To prevent feedback loops when external sources update properties, apply inbound values with the `SetValueFromSource()` extension method, which stamps the write with a `FromSource` origin (source marking is per write, not through an ambient scope):

```csharp
propertyReference.SetValueFromSource(
    source: opcUaSource,
    changedTimestamp: sourceTimestamp,
    receivedTimestamp: DateTimeOffset.Now,
    valueFromSource: newValue);
```

## Lifecycle

The OPC UA client hooks into the interceptor lifecycle system (see [Subject Lifecycle Tracking](tracking.md#subject-lifecycle-tracking)) to clean up resources when subjects are detached.

- When a subject is detached, monitored items in `SubscriptionManager._monitoredItems` are removed
- Polling items in `PollingManager._pollingItems` are also cleaned up
- Property data (OPC UA node IDs) associated with the subject is cleared
- OPC UA subscription items remain on the server until session ends
- A detach never waits for a load or a reconnect, and neither of them tracks items of a subject that was detached meanwhile
- A subject that is detached and attached again after the client browsed the server is not monitored again

See also [Lifecycle Limitations](connectors-opcua.md#lifecycle-limitations) that apply to both client and server.

## Internal Design

> For the reasoning behind the address space loader, its staging and commit model, and the browse primitives, see [OPC UA Client Loader Design](design/opcua-client-loader.md).

### Class Dependency Graph

```
OpcUaSubjectClientSource (SubjectSourceBase: BackgroundService + ISubjectSource)
 ├── owns SourceMetrics                    (from the base: liveness, error, buffers, throughput)
 ├── owns ReconnectionMetrics              (standalone, thread-safe counters)
 ├── owns PollingMetrics                   (standalone, handed to each SessionManager)
 ├── owns ReadAfterWriteMetrics            (standalone, handed to each SessionManager)
 ├── owns IncomingThroughput               (standalone, ThroughputCounter)
 ├── owns OutgoingThroughput               (standalone, ThroughputCounter)
 ├── owns SubscriptionHealthMonitor        (standalone)
 ├── owns OpcUaSubjectLoader               (back-ref to source)
 │    ├── owns OpcUaAttributeLoader        (browses through the load context)
 │    └── creates OpcUaLoadContext         (one per load, disposed when the load ends)
 ├── owns OpcUaClientDiagnostics           (back-ref to source, read-only facade over SourceMetrics)
 ├── creates SessionManager                (back-ref to source)
 │    ├── creates SubscriptionManager      (back-ref to source)
 │    │    ├── uses PollingManager
 │    │    └── uses ReadAfterWriteManager
 │    ├── creates PollingManager           (back-ref to source, receives PollingMetrics)
 │    └── creates ReadAfterWriteManager    (receives ReadAfterWriteMetrics)
 └── creates OutboundWriter
      ├── receives SessionManager
      └── receives ThroughputCounter
```

### Responsibilities

| Class | Role |
|-------|------|
| `OpcUaSubjectClientSource` | Orchestrator. Inherits `SubjectSourceBase` (which owns the pump skeleton: buffer, listen, load initial state, run change queue, retry on failure). Adds the OPC UA-specific health check loop, reconnection logic, and the `ISubjectSource` contract. |
| `SessionManager` | Manages the OPC UA session lifecycle (create, reconnect, dispose). Owns `SubscriptionManager`, `PollingManager`, and `ReadAfterWriteManager`. |
| `SubscriptionManager` | Creates and manages OPC UA subscriptions and monitored items. Routes incoming data change notifications. |
| `OutboundWriter` | Writes property changes to the OPC UA server. Tracks outgoing throughput. |
| `PollingManager` | Polling fallback for nodes that don't support subscriptions. Includes a circuit breaker. |
| `ReadAfterWriteManager` | Schedules read-backs after writes for nodes where exception-based monitoring was revised to sampling. |
| `SubscriptionHealthMonitor` | Retries failed monitored items that may succeed later (transient server errors). |
| `OpcUaSubjectLoader` | Discovers the address space breadth-first and maps nodes to C# properties. Every level is browsed in batches as large as the server accepts, so the number of round-trips grows with the depth of the address space and the number of batches rather than with the number of nodes. |
| `OpcUaAttributeLoader` | Loads the attribute nodes of variable properties round by round, so attributes of attributes are discovered until nothing new appears or `MaxAttributeTraversalDepth` is reached. |
| `OpcUaLoadContext` | Per-load state: the browse cache, the staged subjects, and the queued ownership claims and property bindings that the commit at the end of the load applies. |
| `OpcUaSessionExtensions` | Batched browse and read primitives over `ISession`, including continuation-point handling, batch splitting when the server rejects a size, and deduplication by resolved `NodeId`. |
| `OpcUaClientDiagnostics` | Read-only public facade, a `SourceDiagnostics` narrowed for this connector, that aggregates diagnostics from all internal components. |
| `ReconnectionMetrics` | Thread-safe counters for reconnection tracking (attempts, successes, failures, abandoned). |
| `PollingMetrics`, `ReadAfterWriteMetrics` | Thread-safe counters for the polling fallback and the read-after-write fallback. Owned by the source rather than by the manager that feeds them, so a rebuilt session does not rebase them. |
| `ThroughputCounter` | Lock-free 60-second sliding window rate counter for incoming/outgoing changes per second. |

### Key Design Decisions

**Single-threaded health loop.** `OpcUaSubjectClientSource` runs a single `RunHealthCheckLoopAsync` task that checks session health, triggers reconnection, and detects stalls. The loop is spawned from `StartListeningAsync` via `BackgroundTaskLifetime.Start`, so it is started and stopped together with the listener. The pump skeleton itself lives in `SubjectSourceBase`. All reconnection coordination flows through this loop.

**Back-reference pattern.** Several classes (`SessionManager`, `SubscriptionManager`, `PollingManager`) receive a reference to `OpcUaSubjectClientSource` to access shared state (metrics, throughput counters, error tracking). `OutboundWriter` demonstrates the preferred alternative: receiving only the specific dependencies it needs via constructor parameters.

**Diagnostics as a facade.** `OpcUaClientDiagnostics` navigates through `OpcUaSubjectClientSource` and `SessionManager` to expose a flat public API. `SessionManager` creates and caches its `PollingDiagnostics` and `ReadAfterWriteDiagnostics` wrappers, so repeated reads reuse the same objects without exposing internal types.

### Load Failure and Rollback

A load runs when the source starts listening: on the first connect, and again when a connect attempt failed and is retried. A reconnect of an established connection restores the monitored items of that load and does not browse, so whatever a load left out stays out until the source is restarted.

A load discovers the address space first and changes the model only at the end. Ownership claims and property bindings are queued while browsing and applied by a single commit, claims first, then the bindings deepest level first. A failure before that commit therefore leaves the model at its pre-load state, with one exception: dynamic properties and dynamic attributes are added eagerly during discovery and survive a failed load. They are transient rather than torn state, because the next load re-matches each of them through the OPC UA node attribute it carries and monitors it again.

A lifecycle handler sees a new subject before the model does: it is attached while the load still browses, without a property (`Property` is null and `ReferenceCount` is 0), and its property reference follows at the commit, so the subjects of a failed load are attached and detached without ever being in the model.

A failure inside the commit undoes what that commit did: the ownership claims it established are released, while ownership from a previous successful load is kept, and the bindings it applied are restored in reverse order, except where the application has since written the property itself, in which case the newer value wins. A binding that replaced an existing child detached that child, which released its ownership, so the restored child comes back without ownership or monitoring. The source reconnects after its retry delay, and the load of that connect claims and monitors it again.

The application wins over a load that is running. A subject that it detaches is neither claimed nor monitored, and a reference, collection or dictionary property that it sets after the load has read it keeps the value of the application, with a warning. The rest of the load goes on, and the subjects in that value which the load does not know are not monitored. The one exception is a node that two parents refer to: when the application detaches the parent that the load found it below, the load fails and is repeated, because the subject created for the node belongs to the detached parent. When the application detaches the root subject of the client itself before the commit, the load ends without changing the model and without an error, and logs a warning. Start the source again once the subject is attached again, because a reconnect does not browse.

A subject whose browse did not complete is skipped rather than loaded from a truncated child list. Its properties keep their current values and are not monitored.

A browse or read that fails for a reason about the session, the connection or the server as a whole, such as a timeout, a busy or halted server or a closed session, aborts the load, and the source retries it. Any other failure describes the node or a device behind it, for example a gateway reporting an offline device with `BadNoCommunication`, so the loader logs it and skips that node while the rest of the address space loads.
