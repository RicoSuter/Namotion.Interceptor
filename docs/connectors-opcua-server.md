# OPC UA Server

> Part of the [OPC UA integration](connectors-opcua.md). See also: [Client](connectors-opcua-client.md) | [Mapping Guide](connectors-opcua-mapping.md)

Expose your C# objects as an OPC UA server. The server creates OPC UA nodes from your properties and handles client read/write requests automatically.

## Setup

```csharp
[InterceptorSubject]
public partial class Sensor
{
    [Path("opc", "Value")]
    public partial decimal Value { get; set; }
}

builder.Services.AddSingleton(sensor);
builder.Services.AddOpcUaSubjectServer<Sensor>(
    connectorName: "opc",
    rootName: "MySensor");

// ...
sensor.Value = 42.5m;
await host.StartAsync();
```

For multiple servers, use `AddKeyedOpcUaSubjectServer` with a name and resolve via `[FromKeyedServices("name")]` (see [Diagnostics](#diagnostics)).

Two DI overloads are available with increasing control:

## Resolving the Server

After registration, resolve `IOpcUaSubjectServer` to access diagnostics, the underlying server, and variable node lookups.

**DI (unnamed registration):**

```csharp
var server = serviceProvider.GetRequiredService<IOpcUaSubjectServer>();
```

**DI (keyed registration):**

```csharp
var server = serviceProvider.GetRequiredKeyedService<IOpcUaSubjectServer>("server1");
```

For direct instantiation (without DI), `CreateOpcUaServer` returns `IOpcUaSubjectServer` directly.

## DI Overloads

**Simple generic** - resolves the subject from DI automatically (subject must be registered as a singleton):

```csharp
builder.Services.AddSingleton(machine);
builder.Services.AddOpcUaSubjectServer<Machine>(
    connectorName: "opc",
    rootName: "MyMachine");
```

**Full configuration** - complete control over all settings:

```csharp
builder.Services.AddOpcUaSubjectServer(
    subjectSelector: sp => sp.GetRequiredService<MyRoot>(),
    configurationProvider: sp => new OpcUaServerConfiguration
    {
        ValueConverter = new OpcUaValueConverter(),
        RootName = "Root",
        ApplicationName = "MyOpcUaServer",
        BaseAddress = "opc.tcp://0.0.0.0:4840/",
        NamespaceUri = "http://mycompany.com/machines/",
        BufferTime = TimeSpan.FromMilliseconds(8),
        TelemetryContext = telemetryContext
    });
```

**Parameters:**
- `connectorName` - The connector name used to match `[Path]` attributes (e.g., `"opc"` matches `[Path("opc", "Temperature")]`)
- `rootName` - Optional root folder name under the OPC UA ObjectsFolder

Multiple servers can be registered in the same DI container. Each registration uses keyed singletons internally, so they operate independently.

### Direct Instantiation

For scenarios without DI, create a server directly from a subject:

```csharp
IOpcUaSubjectServer server = subject.CreateOpcUaServer(configuration, logger);
await server.StartAsync(cancellationToken);
```

## Configuration

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `RootName` | `string?` | null | Optional folder name under ObjectsFolder to organize server nodes |
| `ApplicationName` | `string` | "Namotion.Interceptor.Server" | Application name for identification and certificate generation |
| `ApplicationUri` | `string?` | null | Application URI the server certificate carries (`urn:{host name}:Namotion.Interceptor:{ApplicationName}` when null), see [Certificates](#certificates) |
| `BaseAddress` | `string` | "opc.tcp://localhost:4840/" | Server endpoint address |
| `NamespaceUri` | `string` | "http://namotion.com/Interceptor/" | Primary namespace URI for custom nodes |
| `ValueConverter` | `OpcUaValueConverter` | *required* | Converts between C# properties and OPC UA values |
| `Mapper` | `IPropertyMapper<OpcUaPropertyMapping>` | OpcUaCompositeMapper | Maps C# properties to OPC UA nodes (see [Mapping Guide](connectors-opcua-mapping.md)) |
| `BufferTime` | `TimeSpan?` | 8ms | Time window to buffer incoming property changes before publishing to clients |
| `TelemetryContext` | `ITelemetryContext` | NullTelemetryContext | Telemetry integration for logging and diagnostics |
| `AutoAcceptUntrustedCertificates` | `bool` | false | Accept untrusted client certificates (testing/development only) |
| `CleanCertificateStore` | `bool` | false | Empty `{CertificateStoreBasePath}/own` on every start, so the server creates a new certificate each time, see [Certificates](#certificates) |
| `CertificateStoreBasePath` | `string` | "pki" | Base directory for certificate stores |
| `AuthenticateUser` | `Func<UserIdentityToken, IUserIdentity?>?` | null | Decides which users may connect, every user when null, see [User Authentication](#user-authentication) |

Final outbound delivery on stop uses the internal five-second safety bound described in [Flushing On Stop](connectors.md#flushing-on-stop). It cannot be configured per connector.

## Security

### Security Policies

The server supports multiple security policies out of the box:

| Policy | Modes |
|--------|-------|
| Basic256Sha256 | Sign, Sign & Encrypt |
| Aes128_Sha256_RsaOaep | Sign, Sign & Encrypt |
| Aes256_Sha256_RsaPss | Sign, Sign & Encrypt |
| None | No security |

### Certificates

The server follows the client's [store layout](connectors-opcua-client.md#certificate-stores) and [expiry rules](connectors-opcua-client.md#certificate-expiry), with these differences:

- On each start it loads its certificate from `own`, or creates a self-signed one valid for 12 months. It keeps it across restarts unless `CleanCertificateStore` is set, and clients have to trust each new one.
- An expired certificate is replaced only at the next start; until then clients reject it. An override that sets `DisableCertificateAutoCreation` turns off creation and replacement.
- A stored certificate must match the application URI and the host of `BaseAddress`, where `localhost` stands for the host name. Both defaults contain the host name, so after a rename, such as a recreated container, a self-signed certificate is replaced and clients have to trust the new one, while any other certificate fails the start. Keep the host name stable, or set `ApplicationUri` and an explicit host in `BaseAddress`. To start over, delete the certificate from `own/certs` and its key from `own/private`.
- With `AutoAcceptUntrustedCertificates = false`, the default, an untrusted client certificate on a secured connection is written to `rejected/certs`; moving it to `trusted/certs` lets the client connect.
- A failed start is logged, reported in `Diagnostics.LastError` and retried. A certificate that cannot be loaded is reported with its folder, the expected subject and application URI, and the remedies.

### User Authentication

Three authentication methods are supported by default:

| Method | Security Policy | Description |
|--------|----------------|-------------|
| Anonymous | None | No credentials required (default for development) |
| UserName | Basic256Sha256 | Username and password authentication |
| Certificate | Basic256Sha256 | X.509 certificate-based authentication |

To customize authentication policies, override `CreateApplicationInstanceAsync()` in a derived configuration class.

**By default, the server accepts every user**: any user name with any password, and any user certificate. Fewer entries in `UserTokenPolicies` do not change that. To validate users, set `AuthenticateUser`, which returns the identity of an accepted user and null for a refused one:

```csharp
new OpcUaServerConfiguration
{
    AuthenticateUser = token => token switch
    {
        UserNameIdentityToken user when IsPasswordOf(user.UserName, user.DecryptedPassword) =>
            new UserIdentity(token) { GrantedRoleIds = { ObjectIds.WellKnownRole_Operator } },
        X509IdentityToken user when IsTrustedUser(user.CertificateData) => // Compare the thumbprint and check the validity period
            new UserIdentity(token) { GrantedRoleIds = { ObjectIds.WellKnownRole_Engineer } },
        _ => null // Also refuses an AnonymousIdentityToken
    }
};
```

- The server calls the callback for every activation of a session, from the first one after each start or restart. This includes a reconnect and a change of the user. A session that is already active keeps its user when the user is removed or when a change is refused.
- **Keep the callback fast**, for example a lookup in memory. The server answers no request of any session during the call, and every client can cause a call, also with a wrong password. The callback must not wait for the server either. A typical trap is a password hash that is slow on purpose. Use user certificates instead, or long random passwords, for which a fast hash such as SHA-256 is enough.
- The server only checks that the client owns a user certificate. The validity period, the issuer and the revocation are up to the callback. The certificate stores of the server are for client applications and not for users.
- An exception refuses the user and is logged.
- A change of the property takes effect with the next start or restart of the server.
- The server refuses a user itself when the token does not have the type of the policy that the client selected, or when a certificate comes under a policy whose `SecurityPolicyUri` is `None`, because nothing then proves that the client owns the certificate. A policy without a `SecurityPolicyUri` is fine.
- `DecryptedPassword` can be null, for example when neither the endpoint nor any of its user policies has security.
- The roles are in the identity of the session, for custom node managers and the role permissions of nodes. The library itself restricts nothing by role.

### Custom Application Configuration

Override `CreateApplicationInstanceAsync()` for full control over security settings, transport quotas, and server policies:

```csharp
public class MyServerConfiguration : OpcUaServerConfiguration
{
    public override async Task<ApplicationInstance> CreateApplicationInstanceAsync()
    {
        var application = await base.CreateApplicationInstanceAsync();

        var config = application.ApplicationConfiguration;

        // Tighten security; a smaller existing certificate in {CertificateStoreBasePath}/own then fails the start until deleted.
        config.SecurityConfiguration.MinimumCertificateKeySize = 4096;

        // Changed security settings take effect only through UpdateAsync.
        await config.CertificateValidator.UpdateAsync(config);

        // Adjust transport limits
        config.TransportQuotas.MaxMessageSize = 64_000_000;

        // Customize session limits
        config.ServerConfiguration.MaxSessionCount = 50;
        config.ServerConfiguration.MaxSubscriptionCount = 200;

        return application;
    }
}
```

### Default Server Quotas

The following limits are configured by default. Override `CreateApplicationInstanceAsync()` to customize:

| Setting | Default |
|---------|---------|
| Max sessions | 100 |
| Session timeout | 10s - 3600s |
| Max browse continuation points | 100 |
| Min publishing interval | 50ms |
| Max publishing interval | 3600s |
| Max message queue size | 10,000 |
| Max notification queue size | 10,000 |
| Max notifications per publish | 10,000 |
| MaxNodesPerRead | 4,000 |
| MaxNodesPerWrite | 4,000 |
| MaxNodesPerBrowse | 4,000 |
| MaxMonitoredItemsPerCall | 4,000 |

## Subject Deduplication

When the same C# subject instance is referenced from multiple properties in the model (for example, the same `Identification` instance reachable from both a machine root and a building-blocks folder), the server publishes it as a single OPC UA node referenced from each parent rather than creating duplicate nodes. The mapping is keyed by the registered subject identity, so reuse applies whether the property is a single reference, a collection element, or a dictionary value. See [connectors-opcua-client.md](connectors-opcua-client.md#subject-deduplication) for the symmetric client-side behavior.

### BrowseName Limitation

In OPC UA the `BrowseName` is an attribute of the target node, not of the reference pointing at it, so a node has exactly one BrowseName regardless of how many parents reference it. When the same C# subject is reused, the first property to publish it wins: the BrowseName of that property is stored on the node, and every other reference (from the same parent or another) carries the same BrowseName when clients browse it.

This is invisible for the common case where every reusing property uses the same browse name (the typical cross-parent DAG, e.g. both `MyMachine.Identification` and `MachineryBuildingBlocks.Identification` resolve to "Identification"). It is lossy when two properties reference the same instance under different browse names. The most common shape of this is two properties on the **same parent** pointing at one instance:

```csharp
[InterceptorSubject]
public partial class Root
{
    public partial SubA Primary { get; set; }
    public partial SubA Backup { get; set; }   // same instance as Primary
}
```

The server publishes a single node (named after whichever property was registered first) plus a second naked `HasComponent` reference from `Root` to that node. A round-trip client browses two references that are indistinguishable (same target NodeId, same BrowseName) and can only bind one of `Primary` / `Backup`; the other stays unset. If you need both names to round-trip, give each property its own subject instance.

The server logs a warning when it detects this case (BrowseName mismatch between the existing node and the new reference). The address space is still constructed, the warning is purely informational.

## Companion Specifications

The server automatically loads embedded NodeSets for common industrial standards:

- Opc.Ua.Di.NodeSet2.xml (Device Integration)
- Opc.Ua.PADIM.NodeSet2.xml (Process Automation Devices)
- Opc.Ua.Machinery.NodeSet2.xml (Machinery)
- Opc.Ua.Machinery.ProcessValues.NodeSet2.xml (Process values)

Reference these types with `[OpcUaNode(TypeDefinition = "...", TypeDefinitionNamespace = "...")]`.

For mapping patterns with companion specs, see [OPC UA Mapping Guide: Companion Spec Support](connectors-opcua-mapping.md#opc-ua-companion-spec-support).

### Custom Namespaces

Override `GetNamespaceUris()` to register additional namespaces:

```csharp
public class MyServerConfiguration : OpcUaServerConfiguration
{
    public override string[] GetNamespaceUris()
    {
        return [
            .. base.GetNamespaceUris(),
            "http://mycompany.com/custom-types/"
        ];
    }
}
```

### Custom NodeSets

Override `LoadPredefinedNodes()` to load additional companion specification NodeSets:

```csharp
public class MyServerConfiguration : OpcUaServerConfiguration
{
    public override void LoadPredefinedNodes(
        NodeStateCollection collection, ISystemContext context)
    {
        base.LoadPredefinedNodes(collection, context);

        // Load custom NodeSet from embedded resource
        LoadNodeSetFromEmbeddedResource<MyServerConfiguration>(
            "NodeSets.MyCompany.NodeSet2.xml", collection, context);
    }
}
```

The `LoadNodeSetFromEmbeddedResource<T>()` helper loads NodeSet XML files embedded in the assembly of type `T`. The resource name follows the pattern `{AssemblyName}.{ResourcePath}`.

## Diagnostics

`IOpcUaSubjectServer.Diagnostics` exposes a live facade of type `OpcUaServerDiagnostics`. Resolve it once and poll (see [Resolving the Server](#resolving-the-server)).

`OpcUaServerDiagnostics` derives from `ConnectorDiagnostics`, whose members, buffer semantics and read guarantees are described once in [Connector Diagnostics](connectors.md#connector-diagnostics). What follows is what is specific to this server.

**`IsOperational` here means the server has started and is accepting client connections.** This built-in server implements liveness monitoring, but `IsOperational` is `null` before its first protocol-specific observation. It then publishes explicit true or false values. The server restarts itself internally on failure, and the two timestamps split along that line: `OperationalChangeTime` moves on every internal restart, while the inherited `StartTime` marks the current run of the hosted service and does not.

This server measures both throughput directions, so `Throughput.IncomingPerSecond` (client writes to the server) and `Throughput.OutgoingPerSecond` (subject changes pushed to OPC UA nodes) are never `null` here. `OutboundChanges` is the change queue feeding the address space, and its `Capacity` is `null` because that queue is unbounded.

| Member | Meaning |
|---|---|
| `ActiveSessionCount` | Currently active client sessions. |
| `ConsecutiveFailures` | Consecutive startup failures. A gauge that resets on a successful start, which is why it carries no `Total` prefix. See [Resilience](#resilience). |

`LastError` is cleared by a restart of the hosted service, not by the server's own internal restart, so a non-null value means "a start failed, or something escaped the change queue processor, at some point during this run of the hosted service". A failed write into the address space is not one of them: the change queue processor logs and swallows every exception its write handler raises, so those never reach `LastError` at all.

## Direct Server Access

For scenarios the connector does not cover natively (custom node managers, server events, custom session handlers), `IOpcUaSubjectServer.CurrentServer` exposes the underlying `StandardServer` (see [Resolving the Server](#resolving-the-server) for how to obtain the server):

```csharp
if (server.CurrentServer is { } current)
{
    // ... advanced interactions on `current`
}
```

**Lifecycle contract:** read `CurrentServer` immediately before each use. It is `null` when the server is not running (startup, between restart attempts, or after a force-kill), and the instance is recreated on every restart. Never cache the reference.

## Variable Node Resolution

`IOpcUaSubjectServer.TryGetVariableNode` resolves the OPC UA `BaseDataVariableState` created for a tracked property. This is useful for raising server-side events or performing advanced operations on a specific node:

```csharp
if (server.TryGetVariableNode(sensor.GetPropertyReference(nameof(Sensor.Value)), out var variable))
{
    // Use variable for direct OPC UA node operations
}
```

Returns `false` if the property is not exposed by this server, not yet created, its subject was detached, or it was removed during a server restart.

## Resilience

The server automatically restarts on failure using exponential backoff with jitter:

| Failure # | Base Delay | Jitter |
|-----------|-----------|--------|
| 1 | 1s | 0-2s |
| 2 | 2s | 0-2s |
| 3 | 4s | 0-2s |
| 4 | 8s | 0-2s |
| 5 | 16s | 0-2s |
| 6+ | 30s (cap) | 0-2s |

The consecutive failure counter resets when the server starts successfully. Track failure count via `Diagnostics.ConsecutiveFailures`.

## Lifecycle

The OPC UA server hooks into the interceptor lifecycle system (see [Subject Lifecycle Tracking](tracking.md#subject-lifecycle-tracking)) to clean up resources when subjects are detached.

- When a subject is detached, its object and variable nodes are deleted from the address space and its entries in the node manager are removed
- Local tracking is cleaned up immediately to prevent memory leaks

See also [Lifecycle Limitations](connectors-opcua.md#lifecycle-limitations) that apply to both client and server.
