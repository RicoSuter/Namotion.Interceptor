using System.Diagnostics.CodeAnalysis;
using Namotion.Interceptor.Registry.Paths;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>
/// A compiled path pattern. It matches a member path, the path of the member's subject followed by the member, when
/// it matches the whole of it: <c>*</c> alone is one segment, <c>**</c> zero or more. For an allow rule a pattern segment
/// matches a link in any spelling the reader resolves; for a deny rule in any structural spelling, whether or not a
/// property shadows it.
/// </summary>
internal sealed class PathPattern
{
    private const string AnySegments = "**";
    private const string AnyText = "*";
    private const char Quote = '\'';

    private readonly Segment[] _segments;

    // The glob the member's segment must match in every match, or null when the pattern ends in **.
    private readonly string? _memberGlob;

    private PathPattern(Segment[] segments)
    {
        _segments = segments;
        _memberGlob = segments[^1].IsAnySegments ? null : segments[^1].Name;
        if (segments[0].IsAnySegments)
        {
            // A member path ends in the member's segment, so ** alone, or ** and one segment without an index, matches
            // every member path that ends in a matching segment, whatever comes before it.
            SegmentGlob = segments.Length switch
            {
                1 => AnyText,
                2 when segments[1].Index is null => segments[1].Name,
                _ => null
            };
        }
    }

    /// <summary>
    /// Gets the glob over the member's segment that this pattern equals on every member path, or null when the pattern
    /// depends on the member's location. Set for <c>**</c> alone (<c>*</c>) and for <c>**</c> followed by one segment
    /// without an index (that segment).
    /// </summary>
    public string? SegmentGlob { get; }

    /// <summary>
    /// Whether some path of the member's subject could make the pattern match a member with this segment: false when
    /// the pattern's last segment is not <c>**</c> and does not match the segment, whatever the subject's paths are.
    /// </summary>
    public bool CanMatchMember(string memberSegment) => _memberGlob is null || Glob.IsMatch(_memberGlob, memberSegment);

    /// <exception cref="AuthorizationException">The pattern is empty, contains a control or format character, starts with the path separator, is malformed, has an empty segment, has a segment with leading or trailing whitespace, or matches no member because its last segment has an index.</exception>
    public static PathPattern Parse(string pattern, PathProviderBase pathProvider, string? roleName)
    {
        if (pattern.Length == 0)
        {
            throw new AuthorizationException($"A path pattern of {PolicyCompiler.DescribeOwner(roleName)} is empty.");
        }

        if (SelectorText.ContainsInvisibleCharacter(pattern))
        {
            throw new AuthorizationException($"Path pattern '{pattern}' of {PolicyCompiler.DescribeOwner(roleName)} contains an invisible (control or format) character.");
        }

        // A pattern is spelled like the registry's paths. The parser skips a leading separator, so accepting one would
        // give every pattern a second spelling.
        var separator = pathProvider.PathSeparator;
        if (pattern[0] == separator)
        {
            throw new AuthorizationException(
                $"Path pattern '{pattern}' of {PolicyCompiler.DescribeOwner(roleName)} starts with the path separator '{separator}'; patterns start at the root, so remove the leading separator.");
        }

        if (!pathProvider.TryParsePath(pattern, out var parsed, out var error))
        {
            throw new AuthorizationException($"Path pattern '{pattern}' of {PolicyCompiler.DescribeOwner(roleName)} is malformed: {error}");
        }

        if (HasEmptySegment(pattern, pathProvider))
        {
            throw new AuthorizationException($"Path pattern '{pattern}' of {PolicyCompiler.DescribeOwner(roleName)} has an empty segment; '{separator}' may only separate segments.");
        }

        var segments = ToSegments(parsed, pattern, roleName);

        // A member path ends in a member, which has no index, so such a pattern would match nothing.
        if (segments[^1].Index is not null)
        {
            ThrowMatchesNoMember(pattern, prefix: pattern + separator, roleName);
        }

        return new PathPattern(segments);
    }

    // Consecutive ** match what one does, so they are collapsed and **.**.X is classified like **.X.
    private static Segment[] ToSegments(List<(string segment, string? index)> parsed, string pattern, string? roleName)
    {
        var segments = new List<Segment>(parsed.Count);
        foreach (var (name, index) in parsed)
        {
            if (HasOuterWhitespace(name) || (index is not null && HasOuterWhitespace(index)))
            {
                throw new AuthorizationException($"Path pattern '{pattern}' of {PolicyCompiler.DescribeOwner(roleName)} has a segment with leading or trailing whitespace.");
            }

            var isAnySegments = name == AnySegments && index is null;
            if (!isAnySegments || segments.Count == 0 || !segments[^1].IsAnySegments)
            {
                segments.Add(new Segment(name, index, isAnySegments));
            }
        }

        return [.. segments];
    }

    // A deny that silently matches nothing must not compile.
    [DoesNotReturn]
    private static void ThrowMatchesNoMember(string pattern, string prefix, string? roleName)
        => throw new AuthorizationException(
            $"Path pattern '{pattern}' of {PolicyCompiler.DescribeOwner(roleName)} matches no member; use '{prefix}**' for the subject and everything below it, or '{prefix}*' for its members.");

    // The registry's parser skips empty segments, so a doubled or trailing separator would otherwise compile as a
    // pattern other than the one written. Only called for a well-formed pattern that does not start with the separator,
    // so every index is closed.
    private static bool HasEmptySegment(string pattern, PathProviderBase pathProvider)
    {
        var separator = pathProvider.PathSeparator;
        var position = 0;
        var atSegmentStart = true;
        while (position < pattern.Length)
        {
            var character = pattern[position];
            if (character == separator)
            {
                if (atSegmentStart)
                {
                    return true;
                }

                atSegmentStart = true;
                position++;
            }
            else
            {
                position = character == pathProvider.IndexOpen
                    ? SkipIndex(pattern, position + 1, pathProvider.IndexClose)
                    : position + 1;
                atSegmentStart = false;
            }
        }

        return atSegmentStart;
    }

    // Inside an index the separator is literal: a quoted key runs to the next lone quote, any other to the first close.
    private static int SkipIndex(string pattern, int keyStart, char indexClose)
    {
        if (pattern[keyStart] != Quote)
        {
            return pattern.IndexOf(indexClose, keyStart) + 1;
        }

        var position = keyStart + 1;
        while (true)
        {
            var quote = pattern.IndexOf(Quote, position);
            if (quote + 1 < pattern.Length && pattern[quote + 1] == Quote)
            {
                position = quote + 2;
            }
            else
            {
                return quote + 2;
            }
        }
    }

    private static bool HasOuterWhitespace(string text)
        => text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]));

    /// <summary>Whether the pattern matches the member path made of the subject's <paramref name="path"/> and <paramref name="member"/>, in the spellings of a deny rule when <paramref name="isDeny"/> is true.</summary>
    public bool Matches(ReadOnlySpan<PathLink> path, in PathLink member, bool isDeny)
    {
        // The classic glob over segments: backtracking to the last ** suffices, because ** matches any segments and
        // every other pattern segment exactly one, which bounds the work by pattern length times path length.
        var length = path.Length + 1;
        var patternIndex = 0;
        var pathIndex = 0;
        var lastAnySegments = -1;
        var pathAtLastAnySegments = 0;

        while (pathIndex < length)
        {
            if (patternIndex < _segments.Length && _segments[patternIndex].IsAnySegments)
            {
                lastAnySegments = patternIndex++;
                pathAtLastAnySegments = pathIndex;
            }
            else if (patternIndex < _segments.Length && _segments[patternIndex].Matches(pathIndex < path.Length ? path[pathIndex] : member, isDeny))
            {
                patternIndex++;
                pathIndex++;
            }
            else if (lastAnySegments >= 0)
            {
                patternIndex = lastAnySegments + 1;
                pathIndex = ++pathAtLastAnySegments;
            }
            else
            {
                return false;
            }
        }

        while (patternIndex < _segments.Length && _segments[patternIndex].IsAnySegments)
        {
            patternIndex++;
        }

        return patternIndex == _segments.Length;
    }

    private readonly record struct Segment(string Name, string? Index, bool IsAnySegments)
    {
        // The explicit spelling names the property and optionally its index; the bare spelling of an [InlinePaths]
        // key is a name only, so a segment with an index never matches it.
        public bool Matches(in PathLink link, bool isDeny)
            => isDeny
                ? MatchesSpellings(link.StructuralSegment, link.Index, link.StructuralBareKey)
                : MatchesSpellings(link.Segment, link.Index, link.BareKey);

        private bool MatchesSpellings(string? segment, string? index, string? bareKey)
            => MatchesExplicit(segment, index) || (bareKey is not null && Index is null && Glob.IsMatch(Name, bareKey));

        private bool MatchesExplicit(string? segment, string? index)
            => segment is not null && Glob.IsMatch(Name, segment) && MatchesIndex(index);

        private bool MatchesIndex(string? index)
            => Index is null || (index is not null && Glob.IsMatch(Index, index));
    }
}
