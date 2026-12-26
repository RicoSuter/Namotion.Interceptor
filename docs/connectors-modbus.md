# Modbus

The `Namotion.Interceptor.Modbus` package polls Modbus TCP devices into C# objects. Properties are mapped to registers with attributes, and the connector reads them on a fixed interval. This version is a read-only client: local changes are not sent to the device and are replaced by the device value on the next poll.

Dependencies: none beyond Namotion.Interceptor; the Modbus TCP framing is built in.

## Key Features

- Attribute-based mapping of holding registers, input registers, coils and discrete inputs
- U16, S16, U32, S32, U64, S64, F32, String and Boolean values, all four word orders
- Static scaling and dynamic scale factors, also combined (value = raw * scale * 10^exponent)
- Conversion to integer and floating point types, `decimal`, `bool`, `string`, enums, flags enums and their nullable forms
- "Not available" raw patterns mapped to `null`
- Per-subject base addresses, unit IDs, scale factor providers and guard registers for reusable model classes
- Contiguous read batching with a configurable gap, split until the next connect when the device rejects a request
- Discovery hook for firmware gating and runtime discovery
- Automatic reconnection and diagnostics

## Client Setup

```csharp
var builder = Host.CreateApplicationBuilder(args);

var context = InterceptorSubjectContext
    .Create()
    .WithFullPropertyTracking()
    .WithRegistry();

builder.Services.AddSingleton(new HeatMeter(context));
builder.Services.AddModbusSubjectClientSource<HeatMeter>("192.0.2.50");

[InterceptorSubject]
public partial class HeatMeter
{
    [ModbusRegister(0, ModbusDataType.S16, AddressSpace = ModbusAddressSpace.InputRegister, Scale = 0.1)]
    public partial decimal? FlowTemperature { get; set; }

    [ModbusRegister(10, ModbusDataType.U32, AddressSpace = ModbusAddressSpace.InputRegister)]
    public partial long? Energy { get; set; }
}
```

`ModbusRegister` lives in `Namotion.Interceptor.Modbus.Attributes`, the data types and the address and unit ID providers in `Namotion.Interceptor.Modbus`, and the client types (`ModbusClientConfiguration`, `ModbusSubjectClientSource`, `IModbusDiscovery`, `ModbusDiscoveryContext`) in `Namotion.Interceptor.Modbus.Client`. The registration extensions are in `Microsoft.Extensions.DependencyInjection`.

The context needs `WithRegistry()`, because the connector walks the subject tree when it connects, and lifecycle tracking (added by `WithFullPropertyTracking()` or `WithRegistry()`), because the source claims the properties it reads. Without lifecycle tracking, resolving or creating the source throws `InvalidOperationException`; without the registry, every connect attempt fails with `InvalidOperationException`. The configuration is validated when the source is resolved or created and throws `ArgumentException` for a value out of range.

Register a source with its own configuration through the `AddModbusSubjectClientSource(subjectSelector, configurationProvider)` overload, and several sources with `AddKeyedModbusSubjectClientSource`, which makes each one resolvable as a keyed `ModbusSubjectClientSource`. Only one unnamed source can be registered.

To create a source for a subject at runtime, call `subject.CreateModbusClientSource(configuration, logger)`. A device subject that is itself a hosted service and owns its connection starts the source in its own start or run loop and stops and disposes it in its own stop (see [Hosting](hosting.md#a-service-a-hosted-subject-owns)). To run a source for as long as a passive subject is in the graph instead, attach a factory with `subject.AttachHostedService(() => subject.CreateModbusClientSource(configuration, logger))`, and the hosting handler starts, stops and disposes it (see [Hosting](hosting.md#factory-attachment)).

## Register Mapping

`[ModbusRegister(address, dataType)]` maps one property:

| Setting | Default | Meaning |
|---|---|---|
| `AddressSpace` | `HoldingRegister` | `HoldingRegister`, `InputRegister`, `Coil` or `DiscreteInput`. The bit spaces require `Boolean`, and `Boolean` requires a bit space |
| `WordOrder` | `HighWordFirst` | Register and byte order of 32-bit and 64-bit values |
| `Scale` | `1.0` | Static factor, requires a `float`, `double`, `decimal` or `TimeSpan` property |
| `ScaleFactorProperty` | none | Name of an S16 register property on the same subject holding a power-of-ten exponent. Combines with `Scale` (value = raw * scale * 10^exponent), and the named property must not be excluded |
| `Length` | 0 | Register count of `String` values, at least 1 and within the address space |
| `NotAvailableValue` | `None` | Raw pattern mapped to `null`: `SignedMaximum` (0x7FFF, 0x7FFFFFFF or 0x7FFFFFFFFFFFFFFF), `SignedMinimum` (0x8000, 0x80000000 or 0x8000000000000000) or `UnsignedMaximum` (0xFFFF, 0xFFFFFFFF or 0xFFFFFFFFFFFFFFFF) |
| `Minimum`, `Maximum` | `NaN` (no bound) | Inclusive valid range in property value units. A value outside it is mapped to `null` |
| `Access` | `ReadWrite` | Declares writability for a later write stage, not enforced yet |

Addresses are raw protocol addresses, without the `3xxxx`/`4xxxx` documentation prefixes and without the +1 offset some tools use.

Values convert as follows:

- Integer data types convert to any integer type that holds every value of the data type (U16 into `int` but not `short`, U64 into `ulong` but not `long`), to `float`, `double` and `decimal` (unscaled or scaled), to `bool` (non-zero is `true`) and to enums whose underlying type holds every value, including flags enums. Undefined enum values pass through.
- Scaled values require a `float`, `double`, `decimal` or `TimeSpan` property. `decimal` properties scale in decimal arithmetic, so a raw 234 with `Scale = 0.1` is exactly `23.4`.
- F32 converts to `float`, `double`, `decimal` or `TimeSpan`. A NaN, an infinity or a float beyond the `decimal` range becomes `null` on a `decimal?` or `TimeSpan?` property, as does a converted value beyond the `TimeSpan` range on a `TimeSpan?` property. Scaling that overflows `decimal` is an error.
- `TimeSpan` takes the value a `decimal` property would get as seconds, truncated to whole ticks; use `Scale` for other units, such as `Scale = 0.001` for milliseconds.
- String reads two ASCII characters per register up to the first NUL and trims trailing spaces.
- `NotAvailableValue` requires a nullable property and an integer data type, and is checked before scaling. Wherever else the connector sets a value to `null` (a Not Available scale factor, a failing guard, a rejected mapping or `MaximumUnreadCycles`), a property of a non-nullable value type keeps its last value instead.
- `Minimum` and `Maximum` compare the converted value, after `Scale` and the scale factor, in the precision of the property type, so `Scale = 0.01` with `Maximum = 1` accepts a raw 100. Like `NotAvailableValue`, they require a nullable property and apply when the value is read, so the property and its change subscribers see `null`; `NotAvailableValue` is checked first. They require an integer, `float`, `double` or `decimal` property, so not `bool`, enum, `TimeSpan` or `string`, must be finite with `Minimum` not greater than `Maximum`, and are not allowed on a scale factor property. A NaN F32 is outside every set range. Use a `decimal` property when the range edges must be exact, because `double` scaling such as `0.1 * 3` can land above `0.3`.
- With a dynamic scale factor, a value is scaled only with the scale factor of the current poll cycle. A value whose scale factor was not read in any batch of the cycle (its request failed) keeps its previous value. On the next cycle that reads both, its raw registers are compared with the ones last applied, and it is applied when they differ or its scale factor changed. The scale factor may sit in another batch of the same cycle. A scale factor reading as its own `NotAvailableValue` makes its dependents unknown, like an unimplemented point: they are set to `null` once on the cycle it becomes Not Available, and again after a local write, and they are applied in full on the first cycle it is available again. A scale factor cannot have a scale factor of its own: the connect fails with `ModbusConfigurationException`.
- `Scale` combined with a scale factor multiplies both, so a percentage reported as 0 to 100 with an exponent can be converted to a fraction with `Scale = 0.01`.

A subject implementing `IModbusBaseAddressProvider` makes its addresses relative to `BaseAddress`, so one class can describe a repeated block. Base addresses are not inherited by child subjects. `IModbusUnitIdProvider` sets the unit ID for a subject and its children, the nearest one taking precedence; otherwise `ModbusClientConfiguration.UnitId` applies. Base addresses and unit IDs are read on every connect, when the connector builds its read plan.

A subject whose scale factors live on another subject, such as a repeated block sharing the scale factors of its enclosing block, implements `IModbusScaleFactorProvider`. Its `TryGetScaleFactorProperty(propertyName)` returns the S16 property holding the exponent of that mapping, or `null`. It is asked once per mapping on every connect. A mapping takes its scale factor from either the provider or `ScaleFactorProperty`, never both; the value is still converted with the scale factor of the same poll cycle.

Device libraries can derive from `ModbusRegisterAttribute` to preset values such as `AddressSpace` and `NotAvailableValue`. A property carries at most one register attribute, derived ones included. Mappings may overlap, so one register can back several properties, for example a status word read both as an enum and as a flag.

Invalid mappings (for example `Scale` on an `int` property, or `Length` on a non-string) throw `ModbusConfigurationException` naming the property path when the source connects. The connect attempt fails and is retried after `RetryTime`.

### Guard Registers

A device that is restarting, or a block that is absent, may answer reads with zeros that look like valid values. A subject implementing `IModbusGuardProvider` names a guard: a register property of that subject and a condition on its raw registers. The guard applies to the mappings of the subject and of its children, the nearest one taking precedence, like the unit ID. It is read on every connect, when the connector builds its read plan.

- `ModbusGuard.Equal(propertyName, expectedValue)` passes while the registers equal an integer, for example the model ID of a model. The property must have an integer data type (U16, S16, U32, S32, U64 or S64) that can hold the value.
- `ModbusGuard.NotZero(propertyName)` passes while the registers are not all zero, for example the rated capacity of a battery.

Guards are created only through these two factories. The connect fails with `ModbusConfigurationException` when the guard names an empty property name, a property that is not mapped or is excluded, an `Equal` guard on a property that does not have an integer data type, or an expected value outside the data type. It also fails when a value and its scale factor are under different guards (or only one of them is guarded): a failing guard sets the scale factor to `null`, and a value under another guard would then keep its last value indefinitely. Keep a scale factor in the subject of the values it scales, or in a parent whose guard those values inherit. A guard is only resolved when its subject or a child has mapped properties. A mapping whose guard is not claimed by this source (for example because another source owns it) is dropped from this source, together with the values it guards.

The guard is evaluated once per poll cycle, after all requests of the cycle were read, so it may sit in another batch than the values it guards.

- A guard that was read and fails sets every value it guards to `null`, once and not on every cycle, and holds them at `null` until a read of the guard passes: a local write to one of them is set to `null` again, also in a cycle in which the guard is not read. All guarded values are applied again in full on the first cycle in which the guard passes, also those whose raw registers did not change.
- A `String` mapping keeps its last value while its guard fails instead of becoming `null`, so identity such as a manufacturer or serial number stays while a device restarts. It is not updated from a failing cycle either (no zeros or empty strings are applied), and a local write keeps its value until the guard passes. It is applied normally again once the guard passes, that is when its registers changed or it was written locally.
- Under `Equal`, the guard register itself is applied normally, so a consumer still sees the value that failed the guard. Under `NotZero`, the guard register is a measurement and is set to `null` with the values it guards.
- A guard that was not read in a cycle (its request failed) decides nothing: the values it guards keep their last value (or stay `null` after a failed guard) for that cycle, like any other failed read, until `MaximumUnreadCycles` sets them to `null` (see [Resilience](#resilience)).
- A guard or a scale factor that is rejected by the device (see [Resilience](#resilience)) takes its dependents with it: they become unavailable and are set to `null`, instead of silently keeping an old value.

## Discovery

A root subject implementing `IModbusDiscovery` has `DiscoverAsync` called on every connect and reconnect, before the register bindings are resolved. The `ModbusDiscoveryContext` offers raw reads of all four spaces (`ReadHoldingRegistersAsync(address, count, unitId, cancellationToken)` and its siblings, from the configured unit ID unless one is given), `Source` for applying values with `SetValueFromSource`, and `ExcludeProperty` to leave a mapped property unread and unclaimed for this connection. Exclusions are reset on every connect. Exclude registers a device does not support instead of relying on its exception responses: devices differ, and a request that times out counts as a lost connection. Excluding a property does not clear its value, so a property excluded after it was read keeps its last reading unless discovery sets it to `null` with `SetValueFromSource`. Excluding a property that another mapping uses as its scale factor, through `ScaleFactorProperty` or `IModbusScaleFactorProvider`, makes every connect fail with `ModbusConfigurationException`. Discovery may also create, replace or clear child subjects: the bindings are resolved from the subject tree after `DiscoverAsync` returns, so the registers of a new child are read and the properties of a removed child are released.

Await every context call before the next one and before `DiscoverAsync` returns: the context is not thread-safe (a read started while another is in flight throws `InvalidOperationException`), and once `DiscoverAsync` returns it throws `ObjectDisposedException` because polling then uses the connection. A rejected read throws `ModbusResponseException` with the Modbus exception code, and the connection stays usable. Its `IsPermanentRejection` is true for codes 1 to 3 (illegal function, data address or data value), meaning the device does not support the request; other codes, such as 6 (server busy), may pass on a later try. A reply that does not fit the request throws `ModbusProtocolException`, and the connection stays usable too. Throwing from `DiscoverAsync` fails the connect attempt, which is retried after `RetryTime`. Context reads are paced by `ConnectRequestDelay`.

## Building a Device Library

A device library is a set of subject classes for one device family, with the connector underneath.

1. Model the device as subjects grouped by what a user looks for (functions, not register blocks), with plain properties for values and child subjects for components such as sensors. Keep the setters of mapped properties non-public (`internal set`): the connector is read-only, so a local write would only be reverted.
2. Derive a register attribute that presets what every register of the device shares, such as `AddressSpace` and `NotAvailableValue` (see Register Mapping).
3. Give a subject that repeats at several addresses an `IModbusBaseAddressProvider`, and use absolute addresses everywhere else.
4. Implement `IModbusDiscovery` on the root to read version and capability registers on every connect, exclude what the device does not provide rather than probing it (clearing values that an earlier connection read), and create or clear the child subjects of optional parts.
5. Own the source in the device: create it with `CreateModbusClientSource`, restart it when the configuration or a capability read during polling changes, and map `Diagnostics` to the device status whenever `Diagnostics.Changed` or `PollCompleted` is raised (see [Diagnostics](#diagnostics)).
6. Test against an in-process Modbus TCP server, such as FluentModbus `ModbusTcpServer` with a `RequestValidator` that rejects unmapped addresses like the real device.

```csharp
[InterceptorSubject]
public partial class Inverter : IModbusDiscovery
{
    public Inverter()
    {
        StringInput1 = new StringInput(baseAddress: 300);
        StringInput2 = new StringInput(baseAddress: 320);
    }

    [ModbusRegister(100, ModbusDataType.S32, AddressSpace = ModbusAddressSpace.InputRegister, NotAvailableValue = ModbusNotAvailableValue.SignedMinimum)]
    public partial decimal? Power { get; internal set; }

    public partial StringInput StringInput1 { get; internal set; }

    public partial StringInput StringInput2 { get; internal set; }

    public partial Battery? Battery { get; internal set; }

    public async Task DiscoverAsync(ModbusDiscoveryContext context, CancellationToken cancellationToken)
    {
        var batteryRegisters = await context.ReadInputRegistersAsync(200, 1, cancellationToken: cancellationToken);
        Battery = batteryRegisters[0] != 0 ? Battery ?? new Battery() : null;
    }
}

// One class for both inputs: register 0 reads 300 for the first input and 320 for the second.
[InterceptorSubject]
public partial class StringInput : IModbusBaseAddressProvider
{
    public StringInput(int baseAddress)
    {
        BaseAddress = baseAddress;
    }

    public int BaseAddress { get; }

    [ModbusRegister(0, ModbusDataType.U16, AddressSpace = ModbusAddressSpace.InputRegister, Scale = 0.1)]
    public partial decimal? Voltage { get; internal set; }

    [ModbusRegister(1, ModbusDataType.U16, AddressSpace = ModbusAddressSpace.InputRegister, Scale = 0.01)]
    public partial decimal? Current { get; internal set; }
}

[InterceptorSubject]
public partial class Battery
{
    [ModbusRegister(201, ModbusDataType.U16, AddressSpace = ModbusAddressSpace.InputRegister, Scale = 0.1)]
    public partial decimal? StateOfCharge { get; internal set; }
}
```

## Configuration

| Property | Default | Description |
|---|---|---|
| `Host` | required | Host name or IP address |
| `Port` | 502 | TCP port, 1 to 65535 |
| `UnitId` | 1 | Default unit ID |
| `PollingInterval` | 2 s | Interval at which poll cycles start |
| `RequestTimeout` | 5 s | Timeout of the TCP connect and of each request; a request timeout counts as a lost connection |
| `RetryTime` | 10 s | Delay before reconnecting after a lost connection or a failed connect attempt |
| `BufferTime` | 8 ms | Change queue buffer time |
| `ConnectRequestDelay` | 100 ms | Pause between requests while a connection starts up (discovery and initial load), 0 to turn it off |
| `MaximumRegisterGap` | 0 | Unmapped registers or bits a request may span to merge neighbors, 0 to 124 |
| `MaximumUnreadCycles` | null (off) | Poll cycles in a row without a current value after which a mapping is set to `null`, at least 1, see [Resilience](#resilience) |

The time spans must be positive (`BufferTime` and `ConnectRequestDelay` may be zero) and at most 1 hour.

## Batching and Polling

Mappings are grouped by unit ID and space, sorted by address and merged into requests of at most 125 registers or 2000 bits. With the default gap of 0 only contiguous mappings are merged, because many devices reject reads that touch unmapped addresses. Each cycle reads all requests first and then applies only values whose raw registers changed, so an unchanged cycle converts nothing and raises no change events. All values of a cycle share one timestamp, since Modbus carries none.

A string may be longer than one request. Such a mapping is never merged with its neighbors and is read in consecutive requests of at most 125 registers. Modbus cannot read more than 125 registers atomically, so a read equal to the last value needs no further requests, and any other read is read a second time in the same cycle and applied only when both reads agree. Two consecutive matching reads make a torn value, mixing registers from before and after a change, very unlikely but not impossible. When the reads disagree, the mapping keeps its previous value and is read again in the next cycle, so a change that lands during a read pair costs one more read pair. A string that changes faster than one read pair is never applied; when its reads disagree in three cycles in a row, typically because the device updates it continuously, a warning is logged once until two reads agree again. A request of such a mapping that fails is handled like a failed request of its own: the mapping is skipped for that cycle, or marked unavailable when the device rejects it, and the log names the request that failed.

The initial load reads every mapping once before the source reports `Synchronized`. A mapping whose request fails transiently during that load, or a long string whose two reads disagree, keeps its previous value until it is read, and a mapping the device rejects is set to null as described under [Resilience](#resilience); `Synchronized` does not mean every mapping holds a current device value.

A connection is paced while it starts up: every context read of discovery and every request of the initial load wait `ConnectRequestDelay` after the end of the previous request, on the first connect and on every reconnect. The first request after the TCP connect is not delayed, and poll cycles are never paced. Some devices react badly to a burst of requests right after a connect, so the pause spreads the start-up traffic out. Set it to 0 to send the start-up requests back to back.

## Local Writes

Mapped properties are owned by the source, so local changes reach it but are not sent to the device. The source logs a warning once per property and connection and applies the device value again the next time the mapping is read, even when it did not change, so the model converges back to the device state. A mapping that is not read, also one marked unavailable, keeps the local value until it is read again; a mapping the connector holds at `null` (see [Register Mapping](#register-mapping), [Guard Registers](#guard-registers) and [Resilience](#resilience)) is set to `null` again, so a local write never looks like a device value. A local write, including one made in a transaction, is reported to the change queue and to transactions as written, although nothing is sent.

## Resilience

- A request the device rejects as unsupported (exception code 1 illegal function, 2 illegal data address or 3 illegal data value) is re-read one mapping at a time in the same cycle when it spans several mappings. Its mappings keep being read one at a time until the next connect, so a rejected gap register or a device that rejects reads across block boundaries costs one failed request per connect, not one per cycle. A mapping that fails alone with one of these codes, in such a re-read or in a request of its own, is logged once, reported in `Diagnostics.Polling.UnavailablePropertyCount` and skipped until the next connect. Its property is set to null once, so its last value does not look current. A mapping that fails alone with any other code stays isolated but is not marked unavailable.
- A guard or scale factor that is marked unavailable makes its dependents unavailable too, see [Guard Registers](#guard-registers).
- A request answered with any other exception code (for example 4 server failure, 6 server busy or 10 and 11 gateway errors) is transient: it is skipped for that cycle, its mappings keep their last value and the read plan stays unchanged. It is logged once, counted in `Diagnostics.Polling.TotalFailedRequests` and logged again when it succeeds.
- By default a mapping that is not read keeps its last value until it is read, however long that takes. With `MaximumUnreadCycles` set, a mapping that ends that many poll cycles in a row without a current value (its request failed transiently, or its scale factor or guard was not read) is set to `null` once, and again after a local write while it stays unread. It is applied in full on its next cycle with a current value, also when its raw registers did not change, and any cycle with a current value starts the count over. This lets a device behind a gateway that stopped answering one unit (exception 10 or 11) show empty values while the other units keep answering. It only helps when the gateway answers with an exception: a request that times out counts as a lost connection, so a gateway that does not answer at all for one unit drops the connection for all units. A mapping already marked unavailable or set to `null` by its failing guard is not affected again, and `String` mappings keep their last value.
- A value that fails to convert (for example a scale factor exponent outside the `decimal` range) is logged and the property keeps its value.
- Each reply is matched to its request by transaction ID. A reply with another transaction ID, such as a late reply to an earlier request that a device sends after recovering from a hang, is skipped, and the read waits for the matching reply until `RequestTimeout`. Each connection starts at a random transaction ID, so a late reply meant for an earlier connection is unlikely to match.
- A reply that matches but does not fit the request (wrong number of data bytes, wrong function code or wrong unit) throws `ModbusProtocolException`. The connection is still in step, but the source treats it like a lost connection; discovery code that reads through `ModbusDiscoveryContext` can catch it and carry on.
- An I/O error, a timeout or a frame that cannot be delimited (protocol identifier other than 0 or an impossible length) closes the connection. The source reports `Synchronizing`, reconnects every `RetryTime`, runs discovery again, reloads all values and reports `Synchronized`.
- Some devices do not answer reads of unmapped registers at all. The request then times out and the connection is treated as lost, so keep such reads out of the plan (gap 0, `ExcludeProperty`).

## Diagnostics

`ModbusSubjectClientSource.Diagnostics` is a `ModbusClientDiagnostics`, which extends the shared model described in [Connector Diagnostics](connectors.md#connector-diagnostics). `IsOperational` is `null` until the first connect has opened the connection, run discovery and resolved the mappings, and `true` from then on. It drops to `false` when the connection is lost, until a reconnect has done the same again. In both cases it is set before the values are loaded, which `State` reports by reaching `Synchronized`. The claimed property count is measured, throughput is not.

`Changed` (see [Change Notification](connectors.md#change-notification)) covers the connection and its errors, not the polling. For that, the source raises `PollCompleted` after every completed poll cycle and initial load, once its values were applied to the subjects, so a consumer can read polled properties and the `Polling` members on it. A cycle that read no value raises it too: `TotalPolls` has moved and `LastPollTime` has not. A device that shows both subscribes to both, usually with the same handler.

`Polling` adds:

| Member | Meaning |
|---|---|
| `TotalPolls` | Completed poll cycles, including the initial load of every connect |
| `TotalFailedRequests` | Failed read requests of the poll cycles, answered with a Modbus exception response. Includes failed confirming reads of long strings, which `BatchCount` does not count; one-by-one re-reads of a rejected request and discovery reads are not counted |
| `BatchCount` | Read requests per poll cycle, not counting the confirming reads of changed long strings |
| `UnavailablePropertyCount` | Mappings the device rejected, not read until the next connect |
| `LastPollDuration` | Duration of the last poll cycle or initial load, `null` before the first one |
| `LastPollTime` | Time of the last poll cycle that read a value, `null` before any did. A cycle that read no value, for example because every request failed or no mapping is claimed, leaves it unchanged |

## Thread Safety

One connection per source, used by one request at a time: discovery, the initial load and the poll loop run strictly one after another. Values are applied through the source's property writer, like every other connector.

## Lifecycle

Properties of subjects attached after the source connected are picked up on the next reconnect. Detached subjects release the ownership of their properties automatically, but stay in the read plan until the next connect. A property already owned by another source is logged and not read, and neither are the properties that use it as their scale factor.

## Limitations

- No writes (function codes 5, 6, 15 and 16) yet; the connector only issues function codes 1 to 4.
- No Modbus RTU and no Modbus server.
- No [structural changes](connectors.md#structural-changes) during a session: the read plan follows the subject graph as it was at the last connect. A device library changes its structure in discovery and restarts the source when the device's configuration changes.

## References

- [Modbus Application Protocol Specification V1.1b3](https://www.modbus.org/file/secure/modbusprotocolspecification.pdf)
- [Modbus Messaging on TCP/IP Implementation Guide V1.0b](https://www.modbus.org/file/secure/messagingimplementationguide.pdf)
- [FluentModbus](https://github.com/Apollo3zehn/FluentModbus), the Modbus TCP server the tests run against
