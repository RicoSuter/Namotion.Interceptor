using HomeBlaze.Energy.Blazor.Editing.Validation;
using Microsoft.AspNetCore.Components;

namespace HomeBlaze.Energy.Blazor.Editing.Fields;

/// <summary>A field in which the owner types a text that is not always a value. Until it is one, the draft keeps the last value and cannot be saved.</summary>
/// <typeparam name="TValue">The type of the value.</typeparam>
public abstract class TypedField<TValue> : SettingField
    where TValue : struct
{
    private TValue? _shownValue;
    private bool _isShown;

    [CascadingParameter] private EditSection Section { get; set; }

    /// <summary>What a list of problems calls the field, which several parts can have. The label when it is null.</summary>
    [Parameter] public string? ProblemLabel { get; set; }

    /// <summary>The value.</summary>
    [Parameter] public TValue? Value { get; set; }

    /// <summary>Takes the value that the owner has entered, null for an empty field. The dialog renders again by itself.</summary>
    [Parameter] public Action<TValue?>? Changed { get; set; }

    /// <summary>The text as the owner has typed it. It is replaced only when the value changes elsewhere.</summary>
    protected string Text { get; set; } = string.Empty;

    /// <summary>Gets the text of a value.</summary>
    protected abstract string FormatValue(TValue value);

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (!_isShown || !Nullable.Equals(Value, _shownValue))
        {
            (_isShown, _shownValue) = (true, Value);
            Text = Value is { } value ? FormatValue(value) : string.Empty;
        }
    }

    /// <summary>Changes the draft.</summary>
    /// <param name="value">The value, or null for an empty field.</param>
    /// <param name="defaultValue">What the draft then has for an empty field, which does not show it as if it had been typed.</param>
    protected void Accept(TValue? value, TValue? defaultValue = null)
    {
        _shownValue = value ?? defaultValue;
        ForgetText();
        Editor.Edit(() => Changed?.Invoke(value));
    }

    /// <summary>Says why the text is no value.</summary>
    protected void Reject(string reason) =>
        Editor.SetUnreadableInput(Item, Setting, new DraftProblem(Item, Setting, Section, ProblemLabel ?? Label, reason, IsMissing: false));

    /// <summary>Forgets a text that is no value, for a field that disappears.</summary>
    protected void ForgetText() => Editor.SetUnreadableInput(Item, Setting, null);
}
