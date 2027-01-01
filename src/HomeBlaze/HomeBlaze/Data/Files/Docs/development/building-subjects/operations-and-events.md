---
title: Operations and Events
navTitle: Operations and Events
---

# Operations and Events

What a user, an agent or an automation can do with a subject, and what the subject reports as it happens. Part of [Building Custom Subjects](../building-subjects.md).

## Operations

Methods marked with `[Operation]` become executable from the UI. Operations are actions with side effects like starting a process, resetting state, or sending commands.

```csharp
using HomeBlaze.Abstractions.Attributes;

[InterceptorSubject]
public partial class Motor
{
    [State]
    public partial int TargetSpeed { get; set; }

    [State]
    public partial MotorStatus Status { get; set; }

    [Operation(Title = "Set Speed", Description = "Sets the motor target speed", Position = 1)]
    public void SetTargetSpeed(int speed)
    {
        TargetSpeed = Math.Clamp(speed, 0, 3000);
    }

    [Operation(Title = "Emergency Stop", Position = 2)]
    public void EmergencyStop()
    {
        TargetSpeed = 0;
        Status = MotorStatus.Stopped;
    }

    [Query(Title = "Get Diagnostics", Position = 3)]
    public MotorDiagnostics GetDiagnostics()
    {
        return new MotorDiagnostics { Status = Status, Speed = TargetSpeed };
    }

    [Operation(Title = "Run Test", RequiresConfirmation = true, Position = 4)]
    public async Task RunTestAsync(int speed, int durationSeconds, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(durationSeconds);

        var previousSpeed = TargetSpeed;
        TargetSpeed = speed;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(durationSeconds), cancellationToken);
        }
        finally
        {
            TargetSpeed = previousSpeed; // also when the run is canceled
        }
    }
}
```

**Operation attribute options:**

| Option | Description | Example |
|--------|-------------|---------|
| `Title` | Display name (defaults to method name without "Async") | `"Set Speed"` |
| `Description` | Help text shown in the operation dialog and returned to agents by MCP `list_methods`, so write it to stand alone | `"Sets the motor target speed"` |
| `Icon` | MudBlazor icon name | `"Speed"`, `"Stop"` |
| `Position` | Sort position in operations list | `1`, `2`, `3` |
| `RequiresConfirmation` | Show confirmation dialog before executing | `true` |
| `RequiresUserInterface` | Only a person at a user interface can complete the operation, for example because it opens a dialog | `true` |
| `RequiresAdministration` | The operation changes what the application is or who may use it, such as creating subjects or managing users. Only a full administrator runs it, and agents, automations and MCP clients never do. Inherited like confirmation | `true` |
| `Purpose` | What the operation is for. `OperationPurpose.Delete` makes it the subject's Delete button in the browser and `OperationPurpose.Edit` its Edit button instead of an operation button | `OperationPurpose.Delete` |

**Key points:**
- Operations appear as buttons in the subject's property panel, grouped by [category](properties.md#categories)
- Parameters with supported types (primitives, enums, nullable variants) show input dialogs
- Async methods are supported and show a progress indicator
- Methods returning values display the result in a dialog
- An operation or query that returns an `Image` shows the picture in the dialog
- Errors are caught and shown in an error dialog
- Operations with `RequiresConfirmation = true` show a confirmation dialog first and cannot be called through MCP, see [AI Agents](../../administration/ai-agents.md#tools-and-permissions). Use it for operations a person must decide on, such as unlocking, rebooting or installing code
- Confirmation is inherited: an implementation of an interface operation or an override of a base class operation that requires confirmation requires it too, also with its own `[Operation]`, and a `[Query]` in its place becomes an operation that requires confirmation
- Do not require confirmation for safety actions such as an emergency stop; agents must be able to call them
- Operations with `RequiresUserInterface = true` run from the UI as usual, but MCP and agents neither list nor call them, and automations neither offer nor call them, such as **Create** of a storage and its folders, which opens the create dialog. The requirement is inherited like confirmation
- An operation with `Purpose = OperationPurpose.Delete` deletes or removes the subject. The subject browser shows it as the Delete button of the subject's pane, asks for confirmation before it runs it, whether or not it sets `RequiresConfirmation`, and leaves it out of the operation buttons. The confirmation asks "Delete '<name>'?", followed by the operation's `Description` when it has one, so the description should read as a sentence and can name a consequence of the delete. The button is disabled while the operation is, see [Conditional Operations](#conditional-operations-isenabled). Agents see it as an ordinary operation, so `RequiresConfirmation` and `RequiresUserInterface` still decide whether they may call it. It must take no parameter that requires input, otherwise the purpose is ignored. `Purpose` comes from the `[Operation]` attribute of the method itself and, unlike `RequiresConfirmation`, is not inherited: an override or implementation with its own `[Operation]` has only the purpose it sets itself. A subject stored in a file of a storage gets a `Delete` operation from the storage, which requires confirmation, unless it has a delete operation of its own, and so does a folder of a storage, which is enabled only while the folder is empty
- An operation with `Purpose = OperationPurpose.Edit` saves what the subject's [Edit component](creating-and-editing.md#edit-components) edits, which it takes as its parameters. The subject browser shows the Edit button to a person who may run it while it is enabled, the button opens the Edit component, and the component saves by running it through `TryInvokeAsync`, see [Permissions](widgets.md#permissions). The Edit component writes only through the operation and never assigns a member itself. When it has shown a refusal or failure itself, such as through `ISubjectOperationService`, its `SaveAsync` throws `ReportedSaveFailureException`, so that the edit panel keeps the dialog open without reporting it again; the panel reports any other exception. The operation must also persist the subject itself, such as through a store it takes from services: after a save through it, the edit panel does not persist the configuration that contains the subject. It is left out of the operation buttons. Use it for a subject without `[Configuration]` properties whose Edit component changes other members: a subject with `[Configuration]` properties needs a full administrator who may write every one of them to be edited, whatever its Edit operation allows

**Query attribute options:**

`[Query]` takes `Title`, `Description`, `Icon` and `Position` as an operation does, and:

| Option | Description | Example |
|--------|-------------|---------|
| `IsUnfiltered` | The query returns data of other subjects that it cannot filter by the roles of its caller, such as `Get Recent Logs` and `Get Recent Events` of the host system. It is tagged with the opt-in tag `unfiltered`, so only a role that names that tag runs it, see [Unfiltered Queries](../../administration/authorization.md#unfiltered-queries). Inherited like confirmation, so an override keeps it | `true` |

- Prefer a query that filters: one that returns values of other members takes `[FromServices] IUserPermissions` and leaves out what its caller may not read, see [Permissions](widgets.md#permissions). Set `IsUnfiltered` only when its result cannot be filtered that way, such as log lines whose text may hold any value

**Browsable:**

`[Browsable(false)]` from `System.ComponentModel` keeps a method or a subject type out of the lists of user interfaces, and is no access control:

- On an `[Operation]` or `[Query]`, also on an interface method it implements or a method it overrides, the method is not shown as a button and not offered by the path picker, the widget pickers or the operation picker of automations. It stays part of the subject's API: agents list and call it, and a path that a person types into a widget still runs it. Who may run it is decided by roles, see [Authorization](../../administration/authorization.md). Use `[Browsable(false)]` for a method that gives an agent what a person does through other controls, such as `GetOrder` and `SetOrder` of a folder, whose order people change by dragging. Besides the roles of the agent, only `RequiresConfirmation`, `RequiresAdministration` and `RequiresUserInterface` keep an operation from agents
- On a subject class, the subjects of that type and of the types derived from it are internal parts of another subject. They are not listed or counted as children in the browser, not offered by the pickers, not walked by the navigation, and not listed by MCP `browse`, `search` and `list_types`, but are still reached by their path

**Supported parameter types:**
- `string`, `int`, `long`, `double`, `float`, `decimal`, `bool`
- `DateTime`, `DateTimeOffset`, `Guid`, `TimeSpan`
- Nullable versions of the above (`int?`, `bool?`, etc.)
- Enums and nullable enums
- Objects such as records: a form per member, or a JSON field when a member is not a supported type or the parameter is nullable

**Parameter units:**

`[OperationParameter(Unit = ...)]` gives a parameter a `StateUnit`. The operation dialog shows the unit after the input, and MCP `list_methods` returns it in the parameter's `description`.

```csharp
[Operation(Title = "Set Volume", Description = "Sets the volume of this player.")]
public Task SetVolumeAsync([OperationParameter(Unit = StateUnit.Percent)] decimal volume, CancellationToken cancellationToken)
```

A `Percent` parameter is a fraction from 0 to 1, as described under [units](properties.md#state-properties): the dialog takes 0 to 100 and divides by 100, while agents pass the fraction. The description is shown to both, so it leaves the numeric range to the unit instead of stating "0 to 1".

**Parameter editors:**

`[OperationParameter(Editor = "...")]` names the editor the operation dialog enters the parameter with, in place of the field of its type, such as `AuthorizationParameterEditors.RoleNames`, the role picker of "Add User" and "Set Roles". An editor is a component derived from `MethodParameterEditor` and registered with `services.AddMethodParameterEditor<TEditor>(name)`; it reports the value of the parameter type through `ValueChanged`. Without an editor registered under the name, the dialog shows the field of the type. Agents never see the editor and pass the value as for its type.

`[OperationParameter(InitialValueProperty = nameof(...))]` names a property of the same subject whose current value prefills the parameter when the operation is run from the user interface, such as the current roles of a user in "Set Roles" and their display name in "Set Display Name". The value is prefilled only when the person may read the property; a collection prefills an array parameter with its items. Agents are not affected.

**Operations vs Configuration:**
- Use `[Configuration]` for values that should persist and can be edited at any time
- Use `[Operation]` for one-time actions that execute immediately

### Conditional Operations (IsEnabled)

Use `[PropertyAttribute]` with `KnownAttributes.IsEnabled` to conditionally enable/disable operation buttons based on runtime state:

```csharp
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Registry.Attributes;

[InterceptorSubject]
public partial class Server
{
    [State]
    public partial ServiceStatus Status { get; set; }

    [Operation(Title = "Start", Position = 1)]
    public Task StartAsync() { /* ... */ }

    [Derived]
    [PropertyAttribute("Start", KnownAttributes.IsEnabled)]
    public bool Start_IsEnabled => Status == ServiceStatus.Stopped || Status == ServiceStatus.Error;

    [Operation(Title = "Stop", Position = 2)]
    public Task StopAsync() { /* ... */ }

    [Derived]
    [PropertyAttribute("Stop", KnownAttributes.IsEnabled)]
    public bool Stop_IsEnabled => Status == ServiceStatus.Running;
}
```

**Key points:**
- The property attribute name (e.g., `"Start"`) must match the method name without the `Async` suffix
- The `IsEnabled` property should be `[Derived]` so it automatically updates when dependencies change
- When `IsEnabled` is `false`, the button is disabled in the UI
- The attribute name is `IsEnabled`, without the `HomeBlaze:` prefix of the HomeBlaze metadata: it describes the operation itself, so an external source can provide it and a connector that exports attributes shows it under this name
- The button renders again by itself when the derived property changes, because its render read it
- A `[PropertyAttribute("Start", KnownAttributes.DisabledReason)]` string property, also `[Derived]`, says why an operation is disabled: the button shows it as its tooltip. A reason disables the operation by itself, so an operation with a reason needs no `IsEnabled` property. Return null while the operation is enabled

## Services as Operation Parameters

A parameter with `[FromServices]` from `HomeBlaze.Abstractions.Attributes` is resolved from the service provider of the caller instead of being asked from the user or an agent. A nullable parameter is `null` when the service is not registered, any other makes the call fail. A service that only a user interface has, such as one that opens a dialog, also needs `RequiresUserInterface = true` on the operation.

```csharp
[Operation(Title = "Create", RequiresUserInterface = true)]
public Task CreateAsync([FromServices] ISubjectSetupService subjectSetupService, CancellationToken cancellationToken)
```

## Methods for Child Subjects

A subject that implements `IChildMethodProvider` adds operations and queries to the subjects below it, as a storage adds `Delete` to the subjects stored in its files. Only the nearest provider along the chain of first parents is asked. `AddMethods` runs while the subject attaches, so it must not block or write properties that hold subjects, and it can run again for the same subject, so it checks whether the method is already there.

```csharp
public void AddMethods(IInterceptorSubject subject)
{
    if (subject is not Zone zone ||
        subject.TryGetRegisteredSubject() is not { } registered ||
        registered.TryGetProperty("Remove") is not null)
    {
        return;
    }

    var operation = new MethodMetadata(arguments => RemoveZoneAsync(zone, (CancellationToken)arguments![0]!))
    {
        Kind = MethodKind.Operation,
        PropertyName = "Remove",
        Title = "Remove",
        RequiresConfirmation = true,
        Parameters = [new MethodParameter { Name = "cancellationToken", Type = typeof(CancellationToken), IsRuntimeProvided = true }]
    };

    registered.AddProperty("Remove", typeof(MethodMetadata), _ => operation, null);
}
```

## Publishing Events

A subject publishes events by implementing `IObservable<TEvent>` for each event type `TEvent` that implements `IEvent`. Events are discrete occurrences, such as a doorbell press, as opposed to state, which is a property. `IEventBus` relays the events of all subjects in the object graph, each with its source subject, and the Host system keeps the recent ones (see [Recent events](../../administration/monitoring.md#recent-events)).

```csharp
public record DoorbellEvent : IEvent
{
    public required DateTimeOffset Timestamp { get; init; }
}

[InterceptorSubject]
public partial class Doorbell : IObservable<DoorbellEvent>
{
    private readonly Subject<DoorbellEvent> _events = new();

    public IDisposable Subscribe(IObserver<DoorbellEvent> observer) => _events.Subscribe(observer);

    private void OnPressed() => _events.OnNext(new DoorbellEvent { Timestamp = DateTimeOffset.UtcNow });
}
```

Event source rule: the bus calls `Subscribe` while the object graph is being changed, so `Subscribe` must not block, must not take a lock that the subject also holds while it changes the graph, and must not publish synchronously. An Rx `Subject<T>` meets this. See [Messages](../../architecture/design/messages.md) for the bus and its contract.
