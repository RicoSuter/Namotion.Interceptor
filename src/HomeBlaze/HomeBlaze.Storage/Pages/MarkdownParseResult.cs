using System.Collections.Frozen;
using HomeBlaze.Storage.Internal;
using Namotion.Interceptor;

namespace HomeBlaze.Storage.Pages;

/// <summary>What parsing a page produces: its children and the lookups the page keeps for write-back and names.</summary>
public sealed record MarkdownParseResult(
    MarkdownContent Children,
    MarkdownPage? Page,
    IReadOnlyDictionary<int, IInterceptorSubject> BlockSubjects,
    IReadOnlyDictionary<string, IInterceptorSubject> NamedSubjects)
{
    /// <summary>Gets the result of a page without content.</summary>
    public static MarkdownParseResult Empty { get; } = new(
        MarkdownContent.Empty,
        null,
        new Dictionary<int, IInterceptorSubject>(),
        new Dictionary<string, IInterceptorSubject>());

    /// <summary>
    /// The text block that each HTML segment of the parse starts, by the segment. None on a page without content and in a
    /// snapshot that a write published before the read of its text.
    /// </summary>
    internal IReadOnlyDictionary<HtmlSegment, MarkdownTextBlock> TextBlocks { get; init; } =
        FrozenDictionary<HtmlSegment, MarkdownTextBlock>.Empty;

    /// <summary>The full names of the types of blocks that the parse showed as errors because the type is not loaded.</summary>
    internal IReadOnlySet<string> UnresolvedTypeNames { get; init; } = FrozenSet<string>.Empty;
}
