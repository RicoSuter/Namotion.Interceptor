---
title: Creating and Editing
navTitle: Creating and Editing
---

# Creating and Editing

How a user adds a subject and changes its configuration. Part of [Building Custom Subjects](../building-subjects.md).

## Create Dialog

Every registered, non-abstract subject type that implements `IConfigurable` is offered in the create dialog, which is opened from a storage folder, from the markdown editor and from the grid and canvas layouts. The dialog shows a searchable list of types with a group sidebar, and then a configure page for the chosen type. The configure page shows the type's Setup component when it has one, otherwise its Edit component, and otherwise the generated properties editor for its `[Configuration]` properties. The generated editor has no field for a property that holds subjects, such as a slot or a nested configuration subject; such a subject is edited in its own dialog, opened from the subject browser. Setup and Edit components receive `IsCreating = true`. "Back" on the configure page returns to the list. Typing in the search box selects the group "All" so that a match is never hidden behind a group that was selected before, and selecting a group during a search narrows the matches to it.

### Discovery of Devices on the Network

A Discover page lists the devices found on the network, and picking one opens the configure page filled in from the device. Opened from a storage folder, the dialog returns to the Discover page after each Create from a found device, see [Creating several devices](../../architecture/design/discovery.md#creating-several-devices). A type takes part with a subject discovery, see [Writing a Subject Discovery](../subject-discovery.md).

### Describing a Type

The dialog describes a type with attributes on the class. All of them are optional:

| Attribute | Purpose | Without it |
|-----------|---------|------------|
| `[DisplayName("Motor")]` | Title in the list and in the dialog title, in sentence case | Class name split into words in sentence case: `ShellyDevice` becomes "Shelly device" and `HTTPServer` becomes "HTTP server" |
| `[Description("...")]` | One sentence below the title, also searched | No description |
| `[Category("Samples")]` | Group in the sidebar, see [Groups](#groups) | Group "Other", listed last |
| `[SubjectIcon("Settings")]` | Icon in the list, using the same names as `IIconProvider.IconName`. An unknown icon name shows the generic article icon | Icon of the group for a [built-in group](#groups), otherwise a generic icon |

`[DisplayName]`, `[Description]` and `[Category]` come from `System.ComponentModel`, `[SubjectIcon]` from `HomeBlaze.Abstractions.Attributes`. The create dialog attributes, including the two under [Hiding a Type](#hiding-a-type), are read from the class itself and are not inherited from a base class.

```csharp
using System.ComponentModel;
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Microsoft.Extensions.Hosting;
using Namotion.Interceptor.Attributes;

[Category("Samples")]
[Description("Simulated motor with speed control and temperature monitoring")]
[DisplayName("Motor")]
[SubjectIcon("Settings")]
[InterceptorSubject]
public partial class Motor : BackgroundService, IConfigurable
{
    // ...
}
```

`[SubjectIcon]` is needed in addition to `IIconProvider` because the dialog has no instance to ask, and an instance's icon often depends on its state.

### Groups

A type belongs to exactly one group, the one that its `[Category]` names. The sidebar lists the groups alphabetically, with "Other" last. Use the built-in group that says what the type is for:

| Group | Use it for |
|-------|------------|
| Climate | Heating, cooling and weather |
| Dashboard | Layouts and the widgets that are placed in them |
| Energy | Inverters, energy meters, batteries and vehicle chargers |
| Hardware | Local hardware access, such as GPIO pins |
| History | Stores that record history |
| Integrations | Connections to external systems, such as an OPC UA client or server |
| Lighting | Lights and lighting bridges |
| Media | Audio and video players |
| Samples | Examples and simulated devices |
| Switches | Switches, relays and smart plugs |
| System | Parts of HomeBlaze itself, such as storage and plugins |
| Vehicles | Cars and other vehicles, and the accounts that hold them |

When none of them fits, name a new group in `[Category]`. Using the name is all it takes to create the group, and group names are compared ignoring case. A type in such a group that sets no `[SubjectIcon]` gets a generic icon.

On a property or a method, `[Category]` names a [category](properties.md#categories) of the property panel instead.

### Name of a New Subject

Where the new subject needs a name, the dialog asks for it on the configure page and suggests the class name, with a number appended when it is already used (`Motor`, `Motor2`). A name that already exists in the same place is rejected, and the messages name the field by its label ("This file name is already used").

- In a storage folder the field is labelled "File name" and shows the suffix `.json`. The file name is part of the subject's path, and the path is its ID, so it should not be changed later.
- In the markdown editor the field is labelled "Block name" and has no suffix. It becomes the `#name` of the new block, so it must also be a valid block name: it starts with a letter or `_` and contains only letters, digits, `_` and `-`.
- The grid and canvas layouts ask for no name.

### Hiding a Type

Two attributes from `HomeBlaze.Abstractions.Attributes` control whether a type is offered:

- `[ExcludeFromCreation]`: the type is never offered. Use it for a type that only exists as part of another subject, such as the cell of a grid.
- `[SingleInstance]`: the type is offered only while no instance of it exists in the subject graph. An instance of a derived type does not count.

```csharp
using HomeBlaze.Abstractions;
using HomeBlaze.Abstractions.Attributes;
using Namotion.Interceptor.Attributes;

[ExcludeFromCreation]
[InterceptorSubject]
public partial class GridCell : IConfigurable
{
    // ...
}
```

## Edit Components

Edit components provide configuration forms:

```razor
@attribute [SubjectComponent(SubjectComponentType.Edit, typeof(Motor))]
@implements ISubjectEditComponent

<MudTextField @bind-Value="_name"
              @bind-Value:after="OnFieldChanged"
              Label="Name"
              Required="true"
              Immediate="true" />

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [Parameter]
    public bool IsCreating { get; set; }

    private Motor? MotorSubject => Subject as Motor;

    private string _name = string.Empty;
    private string _originalName = string.Empty;

    public bool IsValid => !string.IsNullOrWhiteSpace(_name);
    public bool IsDirty => _name != _originalName;

    public event Action<bool>? IsValidChanged;
    public event Action<bool>? IsDirtyChanged;

    protected override void OnInitialized()
    {
        _name = MotorSubject?.Name ?? string.Empty;
        _originalName = _name;
    }

    private void OnFieldChanged()
    {
        IsValidChanged?.Invoke(IsValid);
        IsDirtyChanged?.Invoke(IsDirty);
    }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        if (MotorSubject != null && IsValid)
        {
            MotorSubject.Name = _name;
            _originalName = _name;
            IsDirtyChanged?.Invoke(false);
        }

        return Task.CompletedTask;
    }
}
```

**ISubjectEditComponent contract:**

| Member | Purpose |
|--------|---------|
| `IsValid` | Can the form be saved? |
| `IsDirty` | Have changes been made? |
| `IsValidChanged` | Event fired when validity changes |
| `IsDirtyChanged` | Event fired when dirty state changes |
| `IsCreating` | Set by the hosting panel: `true` while the subject is being created, `false` while it is edited |
| `SaveAsync` | Persist changes |

A component raises `IsValidChanged` whenever `IsValid` changes. The remarks on `ISubjectEditComponent.IsValidChanged` describe what the dialogs and the page editor do with it. The handler of `@bind-Value:after` runs each time the bound value is committed, whichever way it changed (typing, pasting, autofill), which a key handler such as `OnKeyUp` does not cover. A text field commits its value when it loses focus, and with `Immediate="true"` on every keystroke.

## Edit Component Lifecycle: OnInitialized vs OnParametersSet

**CRITICAL:** Edit components must use `OnInitialized()` or `OnInitializedAsync()`, **NOT** `OnParametersSet()` or `OnParametersSetAsync()`.

**Why?**

`OnParametersSet()` is called **multiple times** whenever any parameter changes, which causes:
- **Loss of user edits**: Form field values are reset to the Subject's current values
- **Broken dirty tracking**: `_original*` values are reset, breaking `IsDirty` logic
- **Poor UX**: Users lose their work mid-edit

**Correct pattern with local state and dirty tracking:**

```razor
@attribute [SubjectComponent(SubjectComponentType.Edit, typeof(Motor))]
@implements ISubjectEditComponent

<MudForm>
    <MudTextField @bind-Value="_name"
                  @bind-Value:after="OnFieldChanged"
                  Label="Name"
                  Required="true"
                  Immediate="true" />

    <MudNumericField @bind-Value="_targetSpeed"
                     @bind-Value:after="OnFieldChanged"
                     Label="Target Speed (RPM)"
                     Min="0" Max="10000"
                     Class="mt-4" />
</MudForm>

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    [Parameter]
    public bool IsCreating { get; set; }

    private Motor? MotorSubject => Subject as Motor;

    // Local backing fields for form inputs
    private string _name = string.Empty;
    private int _targetSpeed;

    // Original values for dirty tracking
    private string _originalName = string.Empty;
    private int _originalTargetSpeed;

    public bool IsValid => !string.IsNullOrWhiteSpace(_name);
    public bool IsDirty => _name != _originalName ||
                           _targetSpeed != _originalTargetSpeed;

    public event Action<bool>? IsValidChanged;
    public event Action<bool>? IsDirtyChanged;

    // ✓ CORRECT: Use OnInitialized - runs once when component is created
    protected override void OnInitialized()
    {
        if (MotorSubject != null)
        {
            // Load values from subject into local fields
            _name = MotorSubject.Name;
            _targetSpeed = MotorSubject.TargetSpeed;

            // Store originals for dirty tracking
            _originalName = _name;
            _originalTargetSpeed = _targetSpeed;
        }
    }

    private void OnFieldChanged()
    {
        IsValidChanged?.Invoke(IsValid);
        IsDirtyChanged?.Invoke(IsDirty);
    }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        if (MotorSubject != null && IsValid)
        {
            // Apply local values back to subject
            MotorSubject.Name = _name;
            MotorSubject.TargetSpeed = _targetSpeed;

            // Update originals after save
            _originalName = _name;
            _originalTargetSpeed = _targetSpeed;

            IsDirtyChanged?.Invoke(false);
        }

        return Task.CompletedTask;
    }
}
```

**For async initialization (e.g., file loading):**

```razor
@implements ISubjectEditComponent

@code {
    [Parameter]
    public IInterceptorSubject? Subject { get; set; }

    private JsonFile? File => Subject as JsonFile;
    private string _originalContent = string.Empty;
    private string _currentContent = string.Empty;

    public bool IsDirty => _currentContent != _originalContent;

    // ✓ CORRECT: Use OnInitializedAsync for async operations
    protected override async Task OnInitializedAsync()
    {
        if (File != null)
        {
            await using var stream = await File.ReadAsync(CancellationToken.None);
            using var reader = new StreamReader(stream);
            _originalContent = await reader.ReadToEndAsync();
            _currentContent = _originalContent;
        }
    }
}
```

**Why OnInitialized works:**

Edit components are **recreated** when editing different subjects. The component lifetime matches the editing session:
- Opening edit dialog → component created → `OnInitialized` runs once
- Editing in dialog → component stays alive, parameters don't change
- Closing/saving → component disposed
- Opening different subject → **new component instance** → `OnInitialized` runs for new subject

**Common mistake to avoid:**

```razor
// ✗ WRONG: Don't use OnParametersSet
protected override void OnParametersSet()
{
    if (MotorSubject != null)
    {
        _name = MotorSubject.Name;         // Overwrites user edits!
        _originalName = _name;              // Resets dirty tracking!
    }
}
```

This pattern applies to:
- **Edit components** (opened via `ISubjectEditService`)
- **The create dialog** (SubjectSetupDialog hosts the same edit components with `IsCreating = true`)
- **Widget components** (if they use local state for inline editing)
- **Configuration editors** (ConfigurationPropertiesEditor pattern)
