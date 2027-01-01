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
@implements ISubjectComponent

<MudPaper Class="pa-4" Elevation="2">
    <MudText Typo="Typo.h6">@MotorSubject?.Name</MudText>
    <MudText>Speed: @MotorSubject?.CurrentSpeed RPM</MudText>

    @if (IsEditing && MotorSubject is not null)
    {
        <!-- Inline editing when page is in edit mode -->
        <MudSlider T="int"
                   Class="edit-mode-interactive"
                   Value="@MotorSubject.TargetSpeed"
                   ValueChanged="@OnSpeedChanged"
                   Min="0" Max="3000" />
    }
</MudPaper>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [CascadingParameter(Name = "IsEditing")]
    public bool IsEditing { get; set; }

    private Motor? MotorSubject => Subject as Motor;

    private void OnSpeedChanged(int speed)
    {
        if (MotorSubject != null)
            MotorSubject.TargetSpeed = speed;
    }
}
```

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

Every other configuration value of any subject is shown by design on a page, while the MCP tools themselves expose only state and refuse `ReadEvaluatedContent`. Mark a value that must not appear on a page as secret.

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

- The chart draws again only for another instance of `HistoryChartData`, so create one when the values change and not in the markup.
- A line takes the points as a history query returns them. A point without a number is a gap. Set `Bucket` when the points are buckets, so that the chart knows how long a single one lasts and accepts that the first one starts before the window.
- The chart draws no legend for lines: their names appear only in the tooltips. Name several lines yourself in `LineLegend`, in the colors of the lines. Bands have a legend.
- The segments of a band fill the window. A span without a known value is a segment with `IsUnknown`.
- Bars (`IsBars`) need a `Bucket`, lines of the same unit and one point per bucket at its start.
- The chart throws an `ArgumentException` for data that breaks these rules, is not in time order or lies outside the window.
