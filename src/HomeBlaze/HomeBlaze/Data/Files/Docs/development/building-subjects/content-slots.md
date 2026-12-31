---
title: Content Slots
navTitle: Content Slots
---

# Content Slots

Part of [Building Custom Subjects](../building-subjects.md).

A widget type can take content from the markdown page it is used on: text, expressions and other widgets. The type declares where the content goes with `[Slot]` on properties, and the page fills these properties from the content of the block. The attribute is in `HomeBlaze.Abstractions.Attributes`.

[Markdown Pages](../../administration/pages.md) is the guide for the page side: the colon lines that open and end a block, the arguments and what a page author sees when something is wrong. [Widgets](../../administration/widgets/overview.md) is the reference of the widgets that ship, and [Page Errors](../../administration/page-errors.md) lists the messages. This section is the side of the widget author. Its samples of page source use the names of that guide: a block starts with a head line of colons and a name, a block whose name has no dot is a slot block, and a closing line is written only where the next head line does not end the block.

## Declaring Slots

The type of the property decides what a block produces, and the name of the slot decides what a block is called on the page.

| Declaration | Blocks on the page | Value of the property |
|-------------|--------------------|-----------------------|
| `[Slot(IsDefault = true)] IInterceptorSubject? Content` | Everything in the widget block that is not a slot block | The content, or `null` when there is none |
| `[Slot] IInterceptorSubject? Footer` | One `Footer` block | The content of that block, or `null` without a block |
| `[Slot("Item")] IInterceptorSubject[] Items` | Any number of `Item` blocks | One content value per block, in page order |
| `[Slot] Sidebar? Sidebar` | One `Sidebar` block with arguments | One `Sidebar` that the page created, or `null` without a block |
| `[Slot("Tab")] Tab[] Tabs` | Any number of `Tab` blocks with arguments | One `Tab` per block, in page order |

**The default slot.** `IsDefault = true` makes a slot the place for everything in the widget block that is not a slot block. `Card` declares its body this way:

```csharp
[Slot(IsDefault = true)]
public partial IInterceptorSubject? Content { get; set; }
```

~~~~markdown
:: HomeBlaze.Components.Card Title="Conveyor Belt"
This text, the expression {{ ../Conveyor/CurrentSpeed }} and the widget below are the value of `Content`.

::: HomeBlaze.Components.Widget Path=../Conveyor
:::
::
~~~~

**A named slot.** Without a name in the attribute, the slot has the name of the property. `Card` declares its footer this way, and the page fills it with a `Footer` block:

```csharp
[Slot]
public partial IInterceptorSubject? Footer { get; set; }
```

~~~~markdown
:: HomeBlaze.Components.Card Title="Conveyor Belt"
The body of the card.

::: Footer
This text is the value of `Footer`.
:::
::
~~~~

**A block name that differs from the property name, and a list of content.** The name in the attribute is what one block is called on the page. An array takes one value per block, so the property has a plural name and the block the singular. `FlowLayout` declares its cells this way:

```csharp
[Slot("Item")]
public partial IInterceptorSubject[] Items { get; set; }
```

~~~~markdown
:: HomeBlaze.Components.FlowLayout
::: Item
The first value of `Items`.
:::
::: Item
The second value of `Items`.
:::
::
~~~~

**A list of typed values.** When the type of the slot is a subject class of your own, the page creates one instance of that class per block. The arguments of the block set the `[Configuration]` properties of the instance, the block can have a `#name`, and the content of the block goes to the default slot of the instance. `TabLayout` gets its tabs this way, and `Tab` is the class of one tab (both shortened):

```csharp
[InterceptorSubject]
public partial class TabLayout : IConfigurable, ITitleProvider
{
    public TabLayout()
    {
        Tabs = [];
    }

    [Slot("Tab")]
    public partial Tab[] Tabs { get; set; }

    public string? Title => null;

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

[InterceptorSubject]
public partial class Tab : IConfigurable
{
    [Configuration]
    public partial string? Title { get; set; }

    [Configuration]
    public partial string? Icon { get; set; }

    [Slot(IsDefault = true)]
    public partial IInterceptorSubject? Content { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
```

~~~~markdown
:: HomeBlaze.Components.TabLayout
::: Tab#cooling Title="Cooling Fan" Icon=AcUnit
The value of `Content` of the first `Tab`.
:::
::: Tab#exhaust Title="Exhaust Fan"
The value of `Content` of the second `Tab`.
:::
::
~~~~

**A single typed value.** The same without an array: one block creates one instance. None of the widgets that ship has such a slot. The `SidebarLayout` of ["A Complete Widget"](#a-complete-widget) below declares one:

```csharp
[Slot]
public partial Sidebar? Sidebar { get; set; }
```

~~~~markdown
:: MyCompany.Widgets.SidebarLayout
::: Sidebar#menu Width=200
The value of `Content` of the `Sidebar`.
:::

The value of `Content` of the layout.
::
~~~~

What a page author cannot do with each kind:

- **Content slots take no arguments**: A block for a slot of the type `IInterceptorSubject` takes no arguments, no `#name` and no `json` block. The page shows an error for them.
- **Typed slots are configured like widget blocks**: A block for a slot with a class of your own takes the `[Configuration]` properties of that class as arguments and in a `json` block, with the same checks as a widget block.
- **One block for a single value**: A second block for a slot that is no array is an error on the page.

**An editor for a list of typed values.** To add or remove a value, the editor of a widget replaces the array with a new one and saves the owner, as the editors of `GridLayout` and `CanvasLayout` do with `RootManager.WriteConfigurationOrWarnAsync`. To change a value, it saves that value, which writes the head line and the `json` block of its block. A new value is written as a block after the last block of the slot, as [Editing in the Page Editor](../../administration/pages.md#editing-in-the-page-editor) describes for cells and nodes. The order of the values is never written, because the text decides it: a save with the values in another order than their blocks is refused, and so is a save with one value twice.

## Rules for a Slot Property

A slot property must meet these rules. A declaration that breaks one cannot be used: every block of that type then shows an error box with the message of the table, with the short type name and a colon before it, like "Gauge: the slot 'Content' needs a setter." No instance is created.

| Rule | Message when it is broken |
|------|---------------------------|
| The property is a `partial` property of an `[InterceptorSubject]` class. The page writes through the intercepted property, which is what attaches the content to the object graph | `the slot 'Content' must be a partial property of a subject class.` |
| The property has a setter | `the slot 'Content' needs a setter.` |
| The type is `IInterceptorSubject`, a subject class, or an array of one of them | `the slot 'Content' must hold subjects.` |
| A subject class as slot type can be created, so it is no interface and no abstract class | `the type GaugeBase of the slot 'Scale' cannot be created because it is abstract or an interface.` |
| The slot name is not empty | `the slot of the property 'Content' needs a name.` |
| The slot name contains no dot, because a name with a dot is a type name on a page | `the slot name 'My.Slot' must not contain a dot.` |
| The slot name can be written as the name of a slot block: it starts with a letter or `_` and has only letters, digits and `_` | `the slot name 'My-Item' cannot be written on a page. A slot name starts with a letter or '_' and has only letters, digits and '_'.` |
| Each slot name is declared once per type | `the slot 'Content' is declared twice.` |
| A type has at most one default slot | `there is more than one default slot.` |
| The default slot has the type `IInterceptorSubject` and is no array | `the default slot 'Content' must be of type IInterceptorSubject.` |

More that a declaration should follow:

- **Name**: The slot name defaults to the property name and is case-sensitive. For an array, set the singular explicitly, like `[Slot("Item")]` on `Items`.
- **Arrays**: Initialize an array property with an empty array in the constructor. All values of one slot have the same type. Mixed types in one list slot are not supported.
- **The class of a typed slot**: It must implement `IConfigurable` and be known to HomeBlaze like every subject type. Otherwise the page shows "The type 'MyCompany.Widgets.Sidebar' of the slot 'Sidebar' could not be created. It must be a registered configurable subject type." Give it a default slot of its own when its blocks should take content. Put `[ExcludeFromCreation]` on it, because it only exists inside its widget and the create dialog would offer it on its own otherwise, see [Hiding a Type](creating-and-editing.md#hiding-a-type).
- **Not configuration on a page**: A slot property is not configuration on a page. Its values live in the text of the page as blocks, and an argument or a name in the `json` block that sets it is an error on the page that says how the slot is filled. Only an empty list of a slot that takes several blocks is ignored in the `json` block, because earlier versions wrote one for every layout. Put `[Configuration]` on it as well only when the same property must also be read and written in a configuration file, as `GridLayout.Cells` does.

## Rendering Slots

A widget component renders a slot with `SubjectComponent` and does not need to know what the content is. The value of a content slot is a subject that stands for the content of the block. Treat it as opaque and render it.

**One slot.** `CardWidget.razor` renders the body and the footer of a card (shortened):

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(Card))]
@implements ISubjectComponent

<MudPaper Class="pa-4 card-widget" Elevation="2">
    <MudText Typo="Typo.h6">@CardSubject?.Title</MudText>

    <SubjectComponent Subject="@CardSubject?.Content" Type="SubjectComponentType.Widget" />

    @if (CardSubject?.Footer is not null)
    {
        <MudDivider Class="my-2" />
        <SubjectComponent Subject="@CardSubject.Footer" Type="SubjectComponentType.Widget" />
    }
</MudPaper>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private Card? CardSubject => Subject as Card;
}
```

**A list slot.** `FlowLayoutWidget.razor` renders one cell per value of `Items` (shortened):

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(FlowLayout))]
@implements ISubjectComponent

<div class="flow-layout" style="display: grid; gap: 16px;">
    @foreach (var item in Flow?.Items ?? [])
    {
        <div class="flow-layout-item">
            <SubjectComponent Subject="@item" Type="SubjectComponentType.Widget" />
        </div>
    }
</div>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private FlowLayout? Flow => Subject as FlowLayout;
}
```

**Typed slot values.** `TabLayoutWidget.razor` reads the configuration of each `Tab` and renders its content (shortened):

```razor
@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(TabLayout))]
@implements ISubjectComponent

@{
    // Read once per render and never kept: a reload assigns a new array.
    var tabs = Layout?.Tabs ?? [];
}

<MudTabs>
    @foreach (var tab in tabs)
    {
        <MudTabPanel Text="@tab.Title">
            <SubjectComponent @key="tab" Subject="@tab.Content" Type="SubjectComponentType.Widget" />
        </MudTabPanel>
    }
</MudTabs>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private TabLayout? Layout => Subject as TabLayout;
}
```

Rules for rendering:

- **`null` renders nothing**: `SubjectComponent` with a slot that is `null` renders nothing. Test for `null` only when the widget shows something around the slot, like the divider of the card. A slot block without content gives a value that is not `null` and renders nothing.
- **Read in the render, keep nothing**: Read slot properties inside the render and do not keep their values in fields. Each component renders again when a property changes that its own render read, wherever and whenever it renders, and a change of the page text assigns new values and new arrays.
- **Not in lifecycle methods**: A value read in `OnInitialized`, `OnParametersSet`, after an `await` or in an event handler is not tracked, because a change renders the component again without running these methods. Read values that the markup shows in the render.
- **Identity of typed values**: A typed value whose block has a `#name` stays the same instance when the page text changes, so a component can compare instances to keep its state. `TabLayoutWidget.razor` keeps the selected tab this way and compares it with the tabs of the current render only.

## A Subject on a Page: Identity and Lifecycle

What a widget author must know about the life of a subject that a page creates. It holds for the subject of a widget block and for a typed slot value alike.

- **`IConfigurable` is required**: A type that a page uses as a block must implement `IConfigurable`, also when it has no configuration, like `ValueList`. For a type without it, the page shows an error that says the type cannot be used as a block.
- **Names of the configuration**: A page names a `[Configuration]` property by its property name, for example `TargetSpeed=1200` on the head line and `"TargetSpeed"` in the `json` block, also for the properties of nested objects and subjects. Configuration files keep camelCase, and a page uses the property names. An explicit JSON name on a property, such as `[JsonPropertyName]`, applies to configuration files only.
- **Creation**: The page creates the subject through the service provider, so constructor injection works, then sets the `[Configuration]` properties that the block names and then fills the slots. It does not call `ApplyConfigurationAsync` for a new subject.
- **Kept across reloads**: The page is read again with every change of its text. While the block stays, the page keeps the instance and updates it in place: it sets every `[Configuration]` property that the block names again, also when the value did not change, calls `ApplyConfigurationAsync`, and assigns the slots again. Expect all of this to run often.
- **A new instance**: The page creates a new instance when the name, the position or the type of the block changes, when an argument is removed from the block, and when the block around it gets a new instance. The section "What an Edit of the Page Keeps" of [Markdown Pages](../../administration/pages.md#what-an-edit-of-the-page-keeps) has the rules as a page author sees them.
- **Slot values**: A content slot keeps its value while its block stays, and a list slot gets a new array on every reload. A slot whose block was removed is set to `null`, or to an empty array.
- **Subjects in the configuration**: A subject that the `json` block holds as a value of a `[Configuration]` property is created again on every reload, because the configuration is applied again. A property that is a slot as well, like the `Child` of a grid cell, is filled from the content of its block and follows the rule for slot values.
- **Release after an error**: The subject of a block that ends as an error box is released again. This also holds for the typed slot values and nested subjects that were created for it. A hosted subject can therefore get `StopAsync` without a preceding `StartAsync`.
- **Failures are shown**: An exception from the constructor, from a property setter or from `ApplyConfigurationAsync` does not take the page down. The block shows an error box with the message of the exception, and the log has the stack trace.
- **Never wait for the own page**: A subject must not wait for a write or a reload of its own page from its constructor, from a property setter or from `ApplyConfigurationAsync`. The reloads of one page run one after the other, so such a wait would never end.
- **Paths**: A subject that resolves a path from its configuration should call `ResolveScopedSubject` or `ResolveScopedValue`, so that the path starts at the page and can use the names of blocks. See [Referencing Other Subjects](paths-and-services.md#referencing-other-subjects).

## A Complete Widget

A layout that shows page content next to a sidebar, from the subject to the component to the page. The sidebar is a typed slot value with a width, and the main content is the default slot.

The subjects, in a subject project as [Project Structure](example.md#project-structure) describes it:

```csharp
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor;
using Namotion.Interceptor.Attributes;

namespace MyCompany.Widgets;

/// <summary>
/// The sidebar of a <see cref="SidebarLayout"/>.
/// </summary>
[ExcludeFromCreation]
[InterceptorSubject]
public partial class Sidebar : IConfigurable
{
    public Sidebar()
    {
        Width = 240;
    }

    /// <summary>
    /// The width of the sidebar in pixels.
    /// </summary>
    [Configuration]
    public partial int Width { get; set; }

    /// <summary>
    /// What the sidebar shows.
    /// </summary>
    [Slot(IsDefault = true)]
    public partial IInterceptorSubject? Content { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>
/// Shows page content next to a sidebar.
/// </summary>
[Category("Dashboard")]
[Description("Shows page content next to a sidebar")]
[InterceptorSubject]
public partial class SidebarLayout : IConfigurable
{
    /// <summary>
    /// The main content.
    /// </summary>
    [Slot(IsDefault = true)]
    public partial IInterceptorSubject? Content { get; set; }

    /// <summary>
    /// The sidebar, created from the <c>Sidebar</c> block.
    /// </summary>
    [Slot]
    public partial Sidebar? Sidebar { get; set; }

    public Task ApplyConfigurationAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}
```

The widget component, in the UI project next to it. `SubjectComponent` is in `HomeBlaze.Components`:

```razor
@using HomeBlaze.Components
@using HomeBlaze.Components.Abstractions
@using HomeBlaze.Components.Abstractions.Attributes
@using Namotion.Interceptor

@attribute [SubjectComponent(SubjectComponentType.Widget, typeof(SidebarLayout))]
@implements ISubjectComponent

@{
    // Read once per render and never kept: a reload can assign another sidebar.
    var sidebar = Layout?.Sidebar;
}

<div style="display: flex; gap: 16px;">
    @if (sidebar is not null)
    {
        <div style="flex: 0 0 @(sidebar.Width)px; min-width: 0;">
            <SubjectComponent Subject="@sidebar.Content" Type="SubjectComponentType.Widget" />
        </div>
    }

    <div style="flex: 1; min-width: 0;">
        <SubjectComponent Subject="@Layout?.Content" Type="SubjectComponentType.Widget" />
    </div>
</div>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private SidebarLayout? Layout => Subject as SidebarLayout;
}
```

A page that uses it:

~~~~markdown
:: MyCompany.Widgets.SidebarLayout#factory
::: Sidebar#menu Width=200
**Motors**

The conveyor runs at {{ ../Conveyor/CurrentSpeed }} RPM.
:::

::: HomeBlaze.Components.Card Title="Conveyor Belt"
:::: HomeBlaze.Components.Widget Path=../Conveyor
::::
:::
::
~~~~

The page author sees the sidebar with a width of 200 pixels at the left and the card at its right. `Width=200` sets `Sidebar.Width`, the text in the `Sidebar` block is `Sidebar.Content`, and the card is `SidebarLayout.Content`.
