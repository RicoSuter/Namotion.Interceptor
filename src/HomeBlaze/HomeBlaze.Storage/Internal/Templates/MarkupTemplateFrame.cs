using System.Collections.Immutable;

namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>One step of rendering a <see cref="MarkupTemplate"/>.</summary>
/// <param name="Kind">What the frame renders.</param>
/// <param name="Text">The markup, the name of the element or the name of the attribute, or null.</param>
/// <param name="ValueIndex">The index of the expression in its block, for <see cref="MarkupTemplateFrameKind.Value"/>.</param>
/// <param name="Parts">The parts of the value, for <see cref="MarkupTemplateFrameKind.Attribute"/>.</param>
public readonly record struct MarkupTemplateFrame(
    MarkupTemplateFrameKind Kind, string? Text = null, int ValueIndex = -1, ImmutableArray<MarkupTemplatePart> Parts = default);
