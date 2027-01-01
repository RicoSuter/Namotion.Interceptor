---
title: Widgets
navTitle: Widgets
---

# Widgets

The Blazor components that show a subject, and what Markdown pages show of it. Part of [Building Custom Subjects](../building-subjects.md).

## Building Subject Components

Subject components are Blazor components that visualize or edit subjects. There are four types:

| Component Type | Interface | Purpose | Example |
|----------------|-----------|---------|---------|
| Widget | `ISubjectComponent` | Compact display, dashboard cards | `MotorWidgetComponent` |
| Edit | `ISubjectEditComponent` | Configuration form, see [Edit Components](creating-and-editing.md#edit-components) | `MotorEditComponent` |
| Setup | `ISubjectEditComponent` | Form for the creation only, see [Setup Components](creating-and-editing.md#setup-components) | `WallboxChargerSetupComponent` |
| Page | `ISubjectComponent` | Full page view | `MarkdownFilePageComponent` |

### Registration

Register components with the `[SubjectComponent]` attribute:

```csharp
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Motor))]
@implements ISubjectComponent

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private Motor? MotorSubject => Subject as Motor;
}
```

### One Instance per Subject

The host keys every subject component by its subject. When `Subject` changes to another subject instance, for example when the reader navigates from one page to another page of the same type or the subject is loaded again, the host disposes the component and creates a new one. `OnParametersSet` still runs when other parameters change for the same subject.

- **State per subject**: Keep the UI state of a subject, such as a pending send, the typed text, subscriptions and JavaScript listeners, in the component. It must not outlive a change of the subject, and the new instance starts without it.
- **Late work**: An awaited call can complete after the component was disposed, such as a chat reply that arrives after the reader moved on. Such a continuation must not touch the state of another subject, and it calls neither `StateHasChanged` nor JavaScript on a disposed component.

### Widget Components

Widgets are compact visual representations shown in dashboards and markdown pages:

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Motor))]
@inject IUserPermissions Permissions
@implements ISubjectComponent

@if (Subject is Motor motor)
{
    <MudPaper Class="pa-4" Elevation="2">
        <MudText Typo="Typo.h6">@(Permissions.Read(motor, static motor => motor.Name, "Motor"))</MudText>

        @if (Permissions.TryRead(motor, static motor => motor.CurrentSpeed, out var currentSpeed))
        {
            <MudText>Speed: @currentSpeed RPM</MudText>
        }

        @if (IsEditing && Permissions.TryRead(motor, static motor => motor.TargetSpeed, out var targetSpeed))
        {
            <!-- Inline editing when page is in edit mode -->
            <MudSlider T="int"
                       Class="edit-mode-interactive"
                       Value="@targetSpeed"
                       ValueChanged="@(speed => motor.TargetSpeed = speed)"
                       Min="0" Max="3000" />
        }
    </MudPaper>
}

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [CascadingParameter(Name = "IsEditing")]
    public bool IsEditing { get; set; }
}
```

`Permissions.Read` and `TryRead` show a value only to a viewer who may read it, see [Permissions](#permissions). The sample sets the property without checking the viewer to stay short; `MotorWidgetComponent` shows the check.

### IsEditing Cascading Parameter

When a page enters edit mode, an `IsEditing` cascading parameter is propagated to all child widgets. This enables inline editing behaviors:

```csharp
[CascadingParameter(Name = "IsEditing")]
public bool IsEditing { get; set; }
```

**Widget editing behaviors:**

| Approach | Description | Example |
|----------|-------------|---------|
| Inline editing | Show editable controls directly in widget | Slider for TargetSpeed |
| Ignore | Read-only widget, no editing support | Status displays |
| Hybrid | Simple fields inline, complex via dialog | Basic fields inline, advanced via dialog |

The page next to the text editor of the Split mode gets `IsEditing` false. Its content is `inert`, so that neither the pointer nor the keyboard reaches a control, and a widget needs nothing to keep the preview from writing the page under the unsaved text of the editor.

### Auto Edit Button

In the Inline mode of a page, a click on a widget selects it, and the host shows a bar with its actions above the top right corner of the widget: select the parent, move up and down, add to its slots with "+", edit and delete. Edit is there when the widget has an Edit component or configuration properties, so a widget without either, such as a `ValueList`, gets no edit button. A double click opens the same edit dialog. The blocks of text of a markdown page are selectable as well and are edited in a Markdown dialog. In the Split mode, the page next to the editor cannot be operated.

- Clicking it opens the edit dialog with the Edit component, or with the generated properties editor without one
- A widget inside another one has an arrow up button that selects the widget around it, and Escape or a click on the page clears the selection
- The content of a widget takes no mouse input while the page is edited, so that a click selects the widget instead of operating it. A part that is meant to be used while the page is edited takes it back with the class `edit-mode-interactive`, as the slider above does, or with `edit-mode-selected-interactive` once its widget is selected
- No boilerplate needed in widget components

### Editor Support

Most widgets need nothing for the editing of a page. The host selects them, shows their bar, moves, adds and deletes their blocks, and opens their edit dialog. Each `[Slot]` gets its entries in the "+" menu, and content that a widget renders with `SubjectComponent`, as [Rendering Slots](content-slots.md#rendering-slots) shows, gets insert lines and selectable blocks of text. The Split preview is `inert` and needs no handling either.

Three cases ask for a few lines:

| Case | What to do | Example |
|------|------------|---------|
| The widget shows nothing on a viewed page | Render a `WidgetChip` while the page is edited inline, so that the widget has an area to click | `ValueMapWidget`, `CalculatedValueWidget`, a `Responsive` whose content the screen hides |
| Parts of the widget become blocks of their own once it is selected | Derive from `SelectionContainingWidgetBase` and render those parts only while `ContainsSelection` is true | The rows of a `ValueList`, the cases of a `ValueMap` |
| The widget has controls that act, such as a button or a switch | Disable them while `IsEditing` is true. The host takes the pointer from the content of a widget while the page is edited, but the keyboard still reaches a control | `DoorLockWidget` |

### Permissions

The person who views a page may not be allowed to do everything a widget offers. `IUserPermissions` from the package `HomeBlaze.Authorization.Abstractions`, injected per circuit, answers what they may do with a registered member: `CanRead`, `CanWrite` and `CanInvoke`, each false as well when they may not read the member or its subject, as every action needs read, except a secret, which an administrator writes when its subject can be reached. `CanRead` of a subject answers whether they see it at all. It raises `Changed` when the answers may have changed, such as after a role change. Without sign-in configured, the user may do nothing. A widget injects it with `@inject IUserPermissions Permissions` and needs no base class: `SubjectComponent`, which hosts every widget, renders it again on `Changed`. A component outside a widget host, such as a menu, derives from `PermissionsComponentBase` from `HomeBlaze.Components.Abstractions`, which renders it again on `Changed`; override `OnPermissionsChanged` to react otherwise, and call the base to keep rendering.

A widget shows every member of a subject only when the viewer may read it, through the read methods of `IUserPermissions` in `UserPermissionsReadExtensions`. Without a subject, they answer as for a hidden property:

| Method | Gives |
|--------|-------|
| `Permissions.Read(device, static device => device.Title, "Device")` | The value, or the fallback when the roles hide the property, its subject, or a subject that is the value |
| `Permissions.TryRead(device, static device => device.IsConnected, out var isConnected)` | False when the roles hide the value, so that a hidden value differs from a null one |
| `Permissions.ReadSubjects(device, static device => device.Pins)` | The child subjects of a collection or dictionary that the roles do not hide, empty when they hide the property |
| `Permissions.TryReadSubjects(device, static device => device.Pins, out var pins)` | False when the roles hide the property, so that a hidden collection differs from an empty one |

The getter is a lambda that reads one property of its parameter, such as `static device => device.Title`. The name of the property comes from its source text, which the compiler passes, so a getter written in any other form, such as a chain, a method call or a captured variable, throws an `ArgumentException`; never pass the text by hand. The getter runs only after the check. A single subject that is the value is also checked for being readable. A collection of subjects, also one typed as an interface that subjects implement such as `IPowerMeter[]`, goes through `ReadSubjects`, which checks each one and leaves out an item that is not a subject. `Read` throws for a collection of a type that derives from `IInterceptorSubject` and does not check the items of any other. A test scans the compiled code of every widget of HomeBlaze and fails on a read of a subject outside such a getter, on a getter that reads another property than its text names, and on a collection of subjects read with `Read` or `TryRead` (`WidgetReadGuardTests` in `HomeBlaze.Host.Tests`). A value must never look like another one because it is hidden:

- **A value that can be missing** renders as missing, such as with a dash, when the roles hide it. Anything else is left out, such as the chip of a connection state, a count or a progress bar, which would otherwise show false or zero.
- **What follows from a value** follows the checked value as well: icons, colors, texts, conditions and tooltips. The icon of an unknown lock state, for example, is neither a locked nor an unlocked lock.
- **A control that shows a current value**, such as a switch or a slider, is left out when the roles hide the value, as it would show off or zero. `Permissions.CanRead(subject, propertyName)` answers whether the viewer is shown a property without its value, which is false as well when the viewer may not read the subject. A control that shows none, such as a button, only needs the check of its operation.

`TeslaVehicleWidget`, `SonosPlayerWidget` and `LuxtronikHeatPumpWidget` are examples. Test a widget with a viewer who may not read one member, as their access tests do with `WidgetAccessTestBase`.

A widget runs an operation of its subject by name through `ISubjectOperationService.InvokeAsync(subject, methodName, arguments, cancellationToken)` from `HomeBlaze.Components.Abstractions`, never by calling the method itself. It checks `CanInvoke` right before the method starts, shows a refusal, such as when the roles changed after the control rendered, in the message box titled `AccessDeniedTexts.Title`, and a failure in the error dialog, and never throws for a failing method. Disable a control the user may not use with the tooltip `AccessDeniedTexts.Tooltip` from `HomeBlaze.Components.Abstractions`:

```razor
@inject IUserPermissions Permissions
@inject ISubjectOperationService OperationService

@{
    var canStop = MotorSubject is { } motor && Permissions.CanInvoke(motor, nameof(Motor.StopAsync));
}
<MudButton Disabled="@(!canStop)" title="@(canStop ? null : AccessDeniedTexts.Tooltip)" OnClick="StopAsync">Stop</MudButton>

@code {
    private Task StopAsync() =>
        OperationService.InvokeAsync(MotorSubject!, nameof(Motor.StopAsync), null, CancellationToken.None);
}
```

The arguments are the parameters of the method that require input, in their order, so `SetSpeedAsync(int speed, CancellationToken cancellationToken)` takes `[speed]`. A component that handles the outcome itself, without these dialogs, calls `TryInvokeAsync` of `UserPermissionsExtensions` from `HomeBlaze.Authorization.Abstractions`, which makes the same check and returns `PermittedOperationOutcome.Denied` on a refusal. A widget that sets a property checks `CanWrite` for its registered member before it writes. The components of HomeBlaze itself, such as the controls of a page, write through `PropertyWriter`, which persists a changed `[Configuration]` property through its owner. A plugin does not reference it and changes configuration through an operation of the subject instead. What a method writes itself is not checked again.

A query that shows values of other members to its caller, as `ReadEvaluatedContent` of a page does, takes `[FromServices] IUserPermissions` and leaves out what they do not allow to read. The caller passes its own: the circuit of a person, and for an agent or an MCP client the permissions of its access policy. An operation that checks what its caller may do takes them the same way, such as `ReplaceContent`, which refuses without `CanInvoke` on its own member and `CanRead` on the `Content` of its page; through MCP an operation gets permissions that read only what the tools list, except the `Content` of the page whose operation runs, write no member, administer nothing, and forward `CanWriteMetadata`, `CanInvoke` and that read to the permissions of the agent or MCP client, see [Security Design](../../architecture/design/security.md#enforcement). Without a registered `IUserPermissions` the default registration denies everything, so treat a missing one as deny-all.

A widget that shows nothing, with a chip while it is edited inline. `Selection` is only set while the page is edited inline, never in the Split preview:

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Schedule))]
@implements ISubjectComponent

@if (IsEditing && Selection is not null)
{
    <WidgetChip Icon="@Icons.Material.Filled.Schedule" Text="Schedule" />
}

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [CascadingParameter(Name = "IsEditing")]
    public bool IsEditing { get; set; }

    [CascadingParameter]
    public WidgetSelection? Selection { get; set; }
}
```

`SelectionContainingWidgetBase` provides `IsEditing`, `Selection` and `ContainsSelection`, and renders the widget again only when the selection enters or leaves it. A widget that overrides `OnParametersSet` calls the base first:

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Schedule))]
@implements ISubjectComponent
@inherits SelectionContainingWidgetBase

@if (IsEditing && Selection is not null)
{
    <WidgetChip Icon="@Icons.Material.Filled.Schedule" Text="Schedule" />

    @if (ContainsSelection && Subject is Schedule schedule)
    {
        @foreach (var entry in schedule.Entries)
        {
            <SubjectComponent Subject="@entry" Type="SubjectComponentType.Widget" />
        }
    }
}

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }
}
```

### Page Components

Page components provide full-page views:

```razor
@attribute [SubjectComponent(SubjectComponentType.Page, typeof(MarkdownFile))]
@implements ISubjectComponent

<CascadingValue Value="@_isEditing" Name="IsEditing">
    <div class="markdown-content">
        @foreach (var widget in GetWidgets())
        {
            <SubjectComponent Subject="@widget" Type="SubjectComponentType.Widget" />
        }
    </div>
</CascadingValue>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private bool _isEditing = false;

    private void ToggleEditMode()
    {
        _isEditing = !_isEditing;
    }
}
```

### Summary

| Feature | Widget | Edit | Page |
|---------|--------|------|------|
| Shows subject data | Yes | Yes | Yes |
| Compact/card format | Yes | No | No |
| Full configuration | No | Yes | No |
| Uses IsEditing | Yes (optional) | No | Yes (provides) |
| Auto edit button | Yes (if Edit component or configuration properties) | N/A | No |

## Page Layout Types

A type whose blocks only lay out a page, such as a card or a tab layout, is marked with `[PageLayout]`. Its blocks act on nothing and hold no secret, so an AI agent whose roles let it run Replace Text or Replace Content of a page may add, change, remove and move them, see [AI Agents](../../administration/ai-agents.md#editing-page-layout). The attributes of its properties decide what such a block may hold:

- A `[SubjectPath]` with a subject type must lead to an existing subject.
- A `[LinkAddress]` may only hold a relative address or one with http, https or mailto.
- A block that sets a `[MediaAddress]`, such as the picture of a card, is no layout block.

```csharp
[PageLayout]
[InterceptorSubject]
public partial class Widget : ITitleProvider, IConfigurable
{
    [Configuration]
    [SubjectPath(typeof(IInterceptorSubject))]
    public partial string Path { get; set; }
}
```

Mark only types whose configuration is plain values and that do nothing but show content.

## Properties Shown on Pages

A `{{ path }}` expression on a page and a [value widget](../../administration/widgets/basics.md#value-widgets) show the value of a property they reach only when the property is readable (`IsReadable`): a partial (intercepted) property, a `[Derived]` property or a property with `[State]`, on the class or through an interface. They also show a value whose state metadata has `PublishesChanges = false`, which automations and virtual subjects do not find. An expression shows nothing and a value widget shows a dash for:

- A plain property, a public property without `[State]` that is no partial or `[Derived]` property. It is registered too but is no tracked value of the subject and can hold internal data, such as the text an agent is still writing. Mark a computed value that pages should show with `[Derived]`.
- A default property of an interface without `[State]`, such as `bool? IsDoorClosed => DoorState switch { ... }`, unless it is marked with `[Derived]`. It is no partial property of the class, so it counts as a plain property otherwise.
- A secret configuration property (`[Configuration(IsSecret = true)]`).
- A property marked with `[ExcludeFromExpressions]`, for a value that can hold secrets in another form, such as the raw source of a file.

A readable property whose value type holds a secret configuration member, such as a record with a property marked `[Configuration(IsSecret = true)]`, renders as empty text, since the text of a record shows its members.

Every other configuration value of any subject is shown by design, also to an AI agent that reads a page with `ReadEvaluatedContent`, while the MCP tools themselves expose only state. Mark a value that must not appear on a page as secret.

```csharp
[ExcludeFromExpressions]
public partial string? Content { get; private set; }
```

## History Chart

A widget or page draws values over time with `HistoryChartView` from `HomeBlaze.History.Components.Shared`, which looks and behaves like the [HistoryChart](../../administration/widgets/history-chart.md) widget. It queries nothing: the component passes the points, for example from [`QueryHistoryAsync`](modeling.md#homeblaze.history.abstractions) or from a calculation of its own.

```razor
@using global::HomeBlaze.Abstractions.Attributes
@using global::HomeBlaze.History.Abstractions
@using global::HomeBlaze.History.Components.Shared

<HistoryChartView Data="_data" MaxHeight="220" />

@code {
    private HistoryChartData? _data;

    private void Show(DateTimeOffset from, DateTimeOffset to, DateTimeOffset startedAt, IReadOnlyList<HistoryPoint> points)
    {
        _data = new HistoryChartData(from, to)
        {
            Lines = [new HistoryChartLine("Power", HistoryChartPalette.GetLineColor(0), points) { Unit = StateUnit.Watt }],
            Bands =
            [
                new HistoryChartBand("Pump",
                [
                    new HistoryStateSegment(from, startedAt, "Off"),
                    new HistoryStateSegment(startedAt, to, "On")
                ])
            ]
        };
    }
}
```

- The chart shows every point it is given. Query only a history that the viewer may read, which `Permissions.CanReadHistory(property)` answers, see [Permissions](#permissions).
- The chart draws again only for another instance of `HistoryChartData`, so create one when the values change and not in the markup.
- A line takes the points as a history query returns them. A point without a number is a gap. Set `Bucket` when the points are buckets, so that the chart knows how long a single one lasts and accepts that the first one starts before the window.
- The chart draws no legend for lines: their names appear only in the tooltips. Name several lines yourself in `LineLegend`, in the colors of the lines. Bands have a legend.
- The segments of a band fill the window. A span without a known value is a segment with `IsUnknown`.
- Bars (`IsBars`) need a `Bucket`, lines of the same unit and one point per bucket at its start.
- The chart throws an `ArgumentException` for data that breaks these rules, is not in time order or lies outside the window.
