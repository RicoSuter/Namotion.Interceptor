namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>One part of the value of an attribute: a text that never changes, or the value of an expression.</summary>
/// <param name="Text">The text, or null for the value of an expression.</param>
/// <param name="ValueIndex">The index of the expression in its block.</param>
public readonly record struct MarkupTemplatePart(string? Text, int ValueIndex = -1);
