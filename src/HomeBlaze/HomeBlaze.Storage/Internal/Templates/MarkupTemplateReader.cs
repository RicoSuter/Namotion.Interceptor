using System.Collections.Immutable;
using System.Net;
using System.Text.RegularExpressions;
using HomeBlaze.Storage.Pages;

namespace HomeBlaze.Storage.Internal.Templates;

/// <summary>
/// Reads the markup of a block into frames that render it element by element, so that a changed value changes only its text
/// or attribute. It reads only markup that a browser builds as written, and gives up on everything else.
/// </summary>
internal sealed partial class MarkupTemplateReader
{
    /// <summary>Stands for the value of an expression in the markup.</summary>
    public const char ValuePlaceholder = '\0';

    private const string WhiteSpace = " \t\n\f\r";

    // A browser stops nesting at 512 elements.
    private const int MaximumDepth = 256;

    private readonly string _markup;
    private readonly ImmutableArray<RenderExpression> _expressions;
    private readonly ImmutableArray<MarkupTemplateFrame>.Builder _frames = ImmutableArray.CreateBuilder<MarkupTemplateFrame>();
    private readonly List<OpenElement> _openElements = [];

    // An element gets frames once a value is read in it, and with it every element around it. The others stay markup.
    private int _writtenElements;
    private int _writtenLength;
    private int _readExpressions;

    // The same markup can occur several times at the top, where each element needs a key of its own.
    private readonly Dictionary<string, int> _topElementCounts = [];
    private int _topElementFrame;

    private MarkupTemplateReader(string markup, ImmutableArray<RenderExpression> expressions)
    {
        _markup = markup;
        _expressions = expressions;
    }

    /// <summary>
    /// Reads the markup of a complete block, in which a <see cref="ValuePlaceholder"/> stands for each of the expressions.
    /// </summary>
    /// <returns>The frames, or default when the markup must be rendered as one string.</returns>
    public static ImmutableArray<MarkupTemplateFrame> Read(string markup, ImmutableArray<RenderExpression> expressions)
    {
        var reader = new MarkupTemplateReader(markup, expressions);
        return reader.ReadTokens() ? reader._frames.ToImmutable() : default;
    }

    private bool ReadTokens()
    {
        for (var position = 0; position < _markup.Length;)
        {
            if (!ReadToken(position, out var end))
            {
                return false;
            }

            position = end;
        }

        WriteMarkup(_markup.Length, _markup.Length);
        return _openElements.Count == 0;
    }

    // Only a start tag needs a match, which is slow and big. A page has several times as many other tokens.
    private bool ReadToken(int start, out int end)
    {
        var parent = _openElements.Count > 0 ? _openElements[^1].Name : null;
        var rest = _markup.AsSpan(start);
        if (rest[0] == ValuePlaceholder)
        {
            end = start + 1;
            if (MarkupElementRules.HoldsOnlyItsParts(parent) || !WriteOpenElements())
            {
                return false;
            }

            WriteMarkup(start, end);
            _frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.Value, Parts: [ReadExpression()]));
            return true;
        }

        // A '<' before white space starts no tag.
        if (rest[0] != '<' || (rest.Length > 1 && WhiteSpace.Contains(rest[1])))
        {
            var length = rest[1..].IndexOfAny('<', ValuePlaceholder);
            end = length < 0 ? _markup.Length : start + 1 + length;

            // A value after an open character reference would become part of it.
            var text = _markup.AsSpan(start, end - start);
            return !(MarkupElementRules.HoldsOnlyItsParts(parent) && text.ContainsAnyExcept(WhiteSpace)) &&
                   !(end < _markup.Length && _markup[end] == ValuePlaceholder && text.LastIndexOf('&') > text.LastIndexOf(';'));
        }

        if (rest.StartsWith("</"))
        {
            var length = rest.IndexOf('>');
            end = start + length + 1;
            if (length < 0 || parent is null || !rest[2..length].TrimEnd(WhiteSpace).SequenceEqual(parent))
            {
                return false;
            }

            CloseElement(start, end);
            return true;
        }

        var token = Tag().Match(_markup, start);
        end = start + token.Length;

        // Without a name it is a comment, which is text in a style element of HTML.
        return token.Success && (token.Groups["start"].Success ? ReadStartTag(token, end) : parent != "style");
    }

    private bool ReadStartTag(Match tag, int end)
    {
        var name = tag.Groups["start"].Value;
        var parent = _openElements.LastOrDefault();
        var isSvg = parent is { IsSvg: true, Name: not MarkupElementRules.ForeignObject };
        var attributes = tag.Groups["attribute"].Captures;
        if (_openElements.Count == MaximumDepth ||
            !MarkupElementRules.IsKnown(name, isSvg) ||
            !MarkupElementRules.CanStandIn(name, parent.Name, isSvg) ||
            (attributes.Count > 1 &&
             attributes.DistinctBy(static attribute => attribute.Value, StringComparer.OrdinalIgnoreCase).Count() != attributes.Count))
        {
            return false;
        }

        // A link closes the link it stands in, a button the button, and many elements the paragraph.
        if ((name is "a" or "button" && _openElements.Exists(element => element.Name == name)) ||
            (!isSvg && MarkupElementRules.ClosesParagraph(name) &&
             _openElements.FindLast(static element => element.Name is "p" or MarkupElementRules.ForeignObject).Name == "p"))
        {
            return false;
        }

        var element = new OpenElement(name, isSvg || name == "svg", tag);
        _openElements.Add(element);
        if (tag.ValueSpan.Contains(ValuePlaceholder) && !WriteOpenElements())
        {
            return false;
        }

        if (element.IsSvg ? tag.Groups["slash"].Success : MarkdownTextBlocks.IsVoidElement(name))
        {
            CloseElement(end, end);
        }

        return true;
    }

    private void CloseElement(int start, int end)
    {
        if (_writtenElements == _openElements.Count)
        {
            WriteMarkup(start, end);
            _frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.CloseElement));
            _writtenElements--;
            if (_writtenElements == 0)
            {
                // With the expressions, which the markup does not name: a page can repeat one pattern for several paths.
                var markup = _markup[_openElements[0].Tag.Index..end];
                var expressions = _expressions[(_readExpressions - markup.Count(ValuePlaceholder)).._readExpressions];
                var source = string.Join(ValuePlaceholder, [markup, .. expressions.Select(static expression => expression.Text)]);
                var number = _topElementCounts[source] = _topElementCounts.GetValueOrDefault(source) + 1;
                _frames[_topElementFrame] = _frames[_topElementFrame] with { Key = new MarkupElementKey(source, number) };
            }
        }

        _openElements.RemoveAt(_openElements.Count - 1);
    }

    private bool WriteOpenElements()
    {
        for (; _writtenElements < _openElements.Count; _writtenElements++)
        {
            var (name, isSvg, tag) = _openElements[_writtenElements];
            if (!MarkupElementRules.CanHoldValue(name, isSvg))
            {
                return false;
            }

            WriteMarkup(tag.Index, tag.Index + tag.Length);
            if (_writtenElements == 0)
            {
                _topElementFrame = _frames.Count;
            }

            _frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.OpenElement, name));

            // Each attribute has one content, which is empty when it has no value.
            foreach (var (attribute, content) in tag.Groups["attribute"].Captures.Zip(tag.Groups["content"].Captures))
            {
                if (!MarkupElementRules.CanSetAttribute(attribute.Value, isSvg) || !TryReadParts(content.Value, out var parts))
                {
                    return false;
                }

                _frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.Attribute, attribute.Value, parts));
            }
        }

        return true;
    }

    // Writes the markup up to the start as it is, and goes on after the end.
    private void WriteMarkup(int start, int end)
    {
        if (start > _writtenLength)
        {
            _frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.Markup, _markup[_writtenLength..start]));
        }

        _writtenLength = end;
    }

    private bool TryReadParts(string content, out ImmutableArray<MarkupTemplatePart> parts)
    {
        parts = default;

        // .NET and a browser must read each character reference as the same characters.
        foreach (Match reference in CharacterReference().Matches(content))
        {
            var decoded = WebUtility.HtmlDecode(reference.Value);
            if (decoded == reference.Value || char.IsControl(decoded[0]) || (decoded.Length == 1 && char.IsSurrogate(decoded[0])))
            {
                return false;
            }
        }

        var builder = ImmutableArray.CreateBuilder<MarkupTemplatePart>();
        var texts = content.Split(ValuePlaceholder);
        for (var index = 0; index < texts.Length; index++)
        {
            if (index > 0)
            {
                builder.Add(ReadExpression());
            }

            if (texts[index].Length > 0)
            {
                builder.Add(new MarkupTemplatePart(WebUtility.HtmlDecode(texts[index])));
            }
        }

        parts = builder.ToImmutable();
        return true;
    }

    // Elements are written from the outside to the inside, so the values are read in the order of the markup.
    private MarkupTemplatePart ReadExpression() => new(null, _expressions[_readExpressions++]);

    [GeneratedRegex(
        """
        \G(?:
            # A comment, up to where a browser ends it.
            <!--(?!-?>)(?:(?!--!?>)[^\0])*-->

            # A start tag. Each attribute has a content, so that their captures match one to one.
          | <(?<start>[A-Za-z][A-Za-z0-9-]*)
            (?>(?:
                [ \t\n\f\r]+(?<attribute>[^\0-\x20"'>/=<\x7F]+)
                (?:
                    [ \t\n\f\r]*=[ \t\n\f\r]*(?:"(?<content>[^"]*)"|'(?<content>[^']*)'|(?<content>[^ \t\n\f\r"'<>=`\0]+))
                  | (?<content>)
                )
            )*)
            [ \t\n\f\r]*(?<slash>/)?>
        )
        """,
        RegexOptions.ExplicitCapture | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Tag();

    // An '&' that starts no complete reference matches alone. HTML 5 gives the two names another character than HTML 4 and .NET.
    [GeneratedRegex("&((?!lang;|rang;)([A-Za-z][A-Za-z0-9]*|#[0-9]+|#[xX][0-9A-Fa-f]+);)?", RegexOptions.ExplicitCapture)]
    private static partial Regex CharacterReference();

    private readonly record struct OpenElement(string Name, bool IsSvg, Match Tag);
}
