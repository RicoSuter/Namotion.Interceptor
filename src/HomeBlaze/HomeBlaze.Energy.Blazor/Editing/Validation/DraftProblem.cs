using HomeBlaze.Energy.Blazor.Editing.Drafts;

namespace HomeBlaze.Energy.Blazor.Editing.Validation;

/// <summary>Why a draft cannot be saved.</summary>
/// <param name="Item">The part of the draft with the wrong setting.</param>
/// <param name="Setting">The name of the property of the part.</param>
/// <param name="Section">The section that shows the part.</param>
/// <param name="Label">What is wrong or missing, such as "Size of the house battery".</param>
/// <param name="Text">A sentence for next to the field.</param>
/// <param name="IsMissing">Whether there is no value yet, which is no mistake while something new is entered.</param>
internal sealed record DraftProblem(DraftItem Item, string Setting, EditSection Section, string Label, string Text, bool IsMissing);
