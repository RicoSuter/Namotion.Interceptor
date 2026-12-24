using HomeBlaze.Energy.Blazor.Editing.Drafts;
using HomeBlaze.Energy.Blazor.Editing.Validation;
using Microsoft.AspNetCore.Components;

namespace HomeBlaze.Energy.Blazor.Editing.Fields;

/// <summary>A field for one setting of the draft, with its problem.</summary>
public abstract class SettingField : ComponentBase
{
    /// <summary>The draft.</summary>
    [CascadingParameter] protected EnergyEditorState Editor { get; set; } = null!;

    /// <summary>The part of the draft that the value belongs to.</summary>
    [Parameter, EditorRequired] public DraftItem Item { get; set; } = null!;

    /// <summary>The name of the property of the part.</summary>
    [Parameter, EditorRequired] public string Setting { get; set; } = null!;

    /// <summary>The label.</summary>
    [Parameter, EditorRequired] public string Label { get; set; } = null!;

    /// <summary>What the setting does.</summary>
    [Parameter] public string? Help { get; set; }

    /// <summary>The id of the element that gets the focus.</summary>
    protected string FieldId => EnergyEditorState.GetFieldId(Item, Setting);

    /// <summary>The test id.</summary>
    protected string TestId => $"energy-field-{Setting}";

    private protected DraftProblem? FindProblem() => Editor.FindProblem(Item, Setting);
}
