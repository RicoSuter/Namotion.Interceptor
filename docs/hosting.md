# Hosting

The `Namotion.Interceptor.Hosting` package integrates interceptor subjects with the .NET Generic Host lifecycle (`Microsoft.Extensions.Hosting`). This works with any host-based application: ASP.NET Core, worker services, console apps, etc. Subjects can either be hosted services themselves (extending `BackgroundService`) or have hosted services attached to them that start and stop dynamically.

## Setup

Configure hosting support in your interceptor context and register it with the host:

```csharp
var builder = Host.CreateApplicationBuilder();

var context = InterceptorSubjectContext
    .Create()
    .WithLifecycle()
    .WithHostedServices(builder.Services);

var host = builder.Build();
await host.StartAsync();
```

The `WithHostedServices()` method:
- Registers a `HostedServiceHandler` that manages service lifecycles
- Automatically enables `WithLifecycle()` for subject attach/detach tracking
- Integrates with the .NET hosting pipeline

## Subject as Hosted Service

A subject can directly extend `BackgroundService` to become a hosted service. When the subject is attached to a context with hosting support, the service automatically starts. When the subject is detached from the context (or the host stops), the service stops.

```csharp
[InterceptorSubject]
public partial class SensorMonitor : BackgroundService
{
    public partial double Temperature { get; set; }
    public partial double Humidity { get; set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            Temperature = ReadTemperatureSensor();
            Humidity = ReadHumiditySensor();

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
}

// Usage
var monitor = new SensorMonitor(context);
// Service starts automatically when attached to context
// Service stops when detached from context or host stops
```

This pattern is useful when the subject's entire purpose is to run a background task that updates its properties.

## Attaching Hosted Services

For more flexibility, you can attach and detach hosted services from subjects at runtime. This allows dynamic background tasks that can be started and stopped independently of the subject's lifecycle.

### Fire-and-Forget Attachment

```csharp
var person = new Person(context);
var backgroundService = new DataSyncService(person);

// Attach - service starts asynchronously
person.AttachHostedService(backgroundService);

// Check attached services
var services = person.GetAttachedHostedServices();

// Detach - service stops asynchronously
person.DetachHostedService(backgroundService);
```

### Awaitable Attachment

When you need to ensure the service has started or stopped before continuing:

```csharp
// Wait for service to start
await person.AttachHostedServiceAsync(backgroundService, cancellationToken);
// Service is now running

// Wait for service to stop
await person.DetachHostedServiceAsync(backgroundService, cancellationToken);
// Service has stopped
```

### Automatic Cleanup

When a subject is detached from its context (e.g., removed from the object graph), all attached hosted services are automatically stopped and removed:

```csharp
var parent = new Parent(context);
var child = new Child();
child.AttachHostedService(new ChildMonitorService(child));

parent.Child = child;  // child attached to context, service running
parent.Child = null;   // child detached, service automatically stopped
```

## Lifecycle Hooks

A hosted service that implements `IHostedLifecycleService`, subject and attached service alike, gets its lifecycle hooks called as the .NET Generic Host defines them:

- **Start**, at host start or later: `StartingAsync`, `StartAsync`, `StartedAsync`. An exception skips the later steps. When nobody awaits the start, the exception is logged; `AttachHostedServiceAsync` throws it.
- **Removal at run time**, when the subject leaves the graph or the service is detached: `StoppingAsync`, `StopAsync`, `StoppedAsync`. All three run, also when the service's start failed. The first exception fails `DetachHostedServiceAsync`, and the others are logged. When nobody awaits the removal, every exception is logged.
- **Host stop**: `StoppingAsync` of every service, then `StopAsync` of every service, then `StoppedAsync` of every service. Each phase completes before the next begins, so a `StoppingAsync` runs while the other services still run. Exceptions are logged and never skip a phase. The host's stop token covers all three phases.

From the start of the stopping phase, attaches and detaches are refused, so no service starts without getting its `StoppingAsync`. A start that is queued or deferred when stopping begins never runs. An `AttachHostedServiceAsync` or `DetachHostedServiceAsync` that is refused or canceled while the host stops completes canceled at once when it passes `CancellationToken.None` or the host's stop token. With any other token, it completes canceled when that token is canceled, when the stop cancels the start token of the services the handler runs, or at the latest when the host's stop token is canceled. A `BackgroundService` links that start token into its stopping token, so a subject that passes its stopping token sees it canceled, as `catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)` expects, unless the host's stop token is canceled first. A service whose detach was refused is stopped by the host stop. Every service the host stop takes over gets the stop hooks, including one whose `StartingAsync` threw and one whose start was still queued. Whether a service whose deferred start never ran gets them is not specified. A removal that is already queued when stopping begins runs its own three hooks meanwhile, so its `StopAsync` can come before the `StoppingAsync` of other services.

Deviations from the Generic Host:

- Host start does not wait for subjects. Their starts are queued, so there is no phase ordering across services at start, and a failing subject does not abort the host.
- The hooks of several services run concurrently, as `StopAsync` does, while the host runs them sequentially by default.
- A hook that ignores the stop token is abandoned when the token is canceled and keeps running beside its service's `StopAsync`. A later exception of that hook is still logged.
- Exceptions of the hooks are logged, not rethrown from `IHost.StopAsync`.
- The order of the services within a phase is unspecified, while the host uses reverse registration order.
- A repeated or concurrent host stop calls no hook again, and waits for the first one only until its own stop token is canceled.

Things to know:

- On SIGTERM or `IHostApplicationLifetime.StopApplication()`, the `ApplicationStopping` token has already fired when `StoppingAsync` runs. The hooks come before any hosted service stops, not before every part of the host.
- A stop that arrives while the host is still starting cancels the start token, so the `ExecuteAsync` of every `BackgroundService` the handler runs is already canceled when `StoppingAsync` runs. The host does the same to its own `BackgroundService`s.
- A service whose start is still running when the host stops gets its `StoppingAsync` once that start ended, without holding up the others, and still before the `StopAsync` of the services the handler runs. The stop cancels the start tokens once the others' stopping phase ended, also while this hook runs, so the hook may find the `ExecuteAsync` of every `BackgroundService` the handler runs already canceled. It is skipped when the stop token is canceled before the start ended.
- A start that ignores its token delays the `StopAsync` of every other service the handler runs until the start ends or the stop token is canceled. In the second case, those services get an already canceled token, and when Docker kills the container first, none of them gets its `StopAsync`.
- In a `StoppingAsync`, a refused `AttachHostedServiceAsync` or `DetachHostedServiceAsync` throws an `OperationCanceledException`: at once with `CancellationToken.None` or the hook's token, and with any other token once that token or the stop token is canceled. It ends the hook unless it is caught. A refusal that carries the host's stop token, or that the stop token completed, is not logged; one that another token caused is logged as a failure, as is any refusal when the host has no stop token (an infinite `ShutdownTimeout`). A hook does not need to detach its services, because the host stop stops them.
- Starts and stops of one context run one at a time, so a long `StoppingAsync` on a removal at run time holds every other start and stop of that context meanwhile.
- A subject registered with `AddHostedSubject<T>()` is started by the host and by the handler today, so it gets every hook twice until that double registration is fixed ([#440](https://github.com/RicoSuter/Namotion.Interceptor/pull/440)).
- Docker kills a container 10 seconds after asking it to stop, while the host allows 30 seconds by default. Raise `stop_grace_period` when the stopping hooks need longer.

A subject that hands control of its device back before anything stops:

```csharp
[InterceptorSubject]
public partial class HeatingController : BackgroundService, IHostedLifecycleService
{
    public partial double Setpoint { get; set; }

    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // Every other hosted service still runs here, so the device is still reachable.
    public Task StoppingAsync(CancellationToken cancellationToken)
        => HandControlBackToDeviceScheduleAsync(cancellationToken);

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => ControlAsync(stoppingToken);
}
```

## Example: Background Service for a Subject

A common pattern is creating a dedicated background service that operates on a subject:

```csharp
public class PersonBackgroundService : BackgroundService
{
    private readonly Person _person;

    public PersonBackgroundService(Person person)
    {
        _person = person;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Initialize
        _person.FirstName = "John";
        _person.LastName = "Doe";

        // Run until cancelled
        await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        // Cleanup
        _person.FirstName = "Stopped";
        return base.StopAsync(cancellationToken);
    }
}

// Usage
var person = new Person(context);
await person.AttachHostedServiceAsync(
    new PersonBackgroundService(person),
    cancellationToken);
```

## Configuration Before Startup

A hosted subject that takes the context in its constructor is attached during construction, which queues its service start. Object initializers, property assignments and deserializers all run afterwards, so the service can start against a subject that is not configured yet.

Either build the subject detached, configure it and attach it once it is ready, or keep the context-taking constructor and wrap the work in a start deferral:

```csharp
using (context.DeferHostedServiceStarts())
{
    var person = new Person(context) { FirstName = "John", LastName = "Doe" };
    person.AttachHostedService(new PersonBackgroundService(person));
}
```

Attaching still takes effect immediately: the subject joins the graph and is visible to the registry and to sources. Only the service start waits for the block to exit.

The contract:

- The deferral applies to the current execution flow, including asynchronous work awaited inside the block. Attaches made from other flows keep starting immediately.
- Leaving the block releases the captured starts, including when configuration throws. There is nothing to call on success and no way to report failure through the deferral, so validating configuration stays with the service and its caller.
- A captured start waits for its own deferral and for every deferral enclosing it.
- Do not await a captured service's start inside its own block, because that start cannot run until the block exits.
- Detaching a subject before the block exits cancels its pending start, so the service never runs.
- A deferral that is never disposed holds its starts until the host shuts down. There is no timeout.
- Dispose deferrals in reverse creation order, which nested `using` blocks do. Repeated or out-of-order disposal does not throw, but which attaches such a deferral still covers is then undefined.
- `DeferHostedServiceStarts()` returns null on a context without hosting support, and `using` accepts that.

`AddHostedSubject<T>()` wraps construction and its `configure` callback in a start deferral, so subjects registered through dependency injection are configured before they start.

## Queued Starts and Startup Completion

Attaching a hosted service queues its `StartAsync` without waiting for it. Any subsystem that treats "the graph has finished starting" as a completion point would otherwise pass that point while a queued start is still on its way in.

A subsystem says so by implementing `IStartupCompletion` and registering it on the context. Before queueing a start, the hosting layer defers startup completion on every reachable `IStartupCompletion` and releases those completion deferrals once the start has actually run, including when the start throws. Both attach paths do this, awaiting and fire-and-forget alike: awaiting the start blocks the caller, but it does not block whatever else is deciding that startup is finished, so the gap still needs deferring.

Completion deferrals are counted, so nested attaches compose: a service that attaches children during its own `StartAsync` defers completion for them before its own deferral is released.

`SourceMonitor` is the one implementation in this repository. It is what makes an attached source count towards source registration from the moment it is attached rather than from the moment it finally starts, so a synchronization wait cannot complete against a tree whose sources have not registered yet. See [Applications That Create Sources at Runtime](connectors-monitoring.md#applications-that-create-sources-at-runtime).

## For Library Authors

If you're building a library that provides hosted subjects, see [Subject Guidelines - Implementing Hosted Subjects for DI](subject-guidelines.md#implementing-hosted-subjects-for-di) for the recommended pattern using `AddHostedSubject<T>()`.
