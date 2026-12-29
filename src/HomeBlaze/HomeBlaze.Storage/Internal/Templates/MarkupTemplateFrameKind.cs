namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>What a <see cref="MarkupTemplateFrame"/> renders.</summary>
public enum MarkupTemplateFrameKind
{
    /// <summary>Markup that never changes.</summary>
    Markup,

    /// <summary>The value of an expression as text.</summary>
    Value,

    /// <summary>The start of an element, which the frames of its attributes follow.</summary>
    OpenElement,

    /// <summary>An attribute of the element that was opened last.</summary>
    Attribute,

    /// <summary>The end of the element that was opened last and is still open.</summary>
    CloseElement
}
