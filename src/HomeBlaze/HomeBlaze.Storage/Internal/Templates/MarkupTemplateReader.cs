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
    /// <summary>Stands for the value of an expression in the markup. No HTML contains it.</summary>
    public const char ValuePlaceholder = '\0';

    // A browser stops nesting at 512 elements.
    private const int MaximumDepth = 256;

    private readonly string _markup;
    private readonly List<Token> _tokens = [];
    private readonly List<AttributeSpan> _attributes = [];

    // The indexes of the start tags of the open elements.
    private readonly List<int> _openElements = [];

    private int _position;

    private MarkupTemplateReader(string markup)
    {
        _markup = markup;
    }

    /// <summary>
    /// Reads the markup of a complete block, in which every value is a <see cref="ValuePlaceholder"/>.
    /// </summary>
    /// <returns>The frames, or default when the markup must be rendered as one string.</returns>
    public static ImmutableArray<MarkupTemplateFrame> Read(string markup)
    {
        var reader = new MarkupTemplateReader(markup);
        return reader.ReadTokens() ? reader.CreateFrames() : default;
    }

    private bool ReadTokens()
    {
        while (_position < _markup.Length)
        {
            var isRead = GetCharacter(0) != '<' || IsWhiteSpace(GetCharacter(1)) ? ReadText()
                : GetCharacter(1) == '!' ? ReadComment()
                : GetCharacter(1) == '/' ? ReadEndTag()
                : ReadStartTag();
            if (!isRead)
            {
                return false;
            }
        }

        return _openElements.Count == 0;
    }

    private bool ReadText()
    {
        // The first character can be a '<' that starts no tag.
        var start = _position++;
        if (_markup[start] == ValuePlaceholder)
        {
            return AddValue(start);
        }

        while (_position < _markup.Length && _markup[_position] is not ('<' or ValuePlaceholder))
        {
            _position++;
        }

        var text = _markup.AsSpan(start, _position - start);
        if (MarkupElementRules.HoldsOnlyItsParts(GetOpenElementName()) && text.ContainsAnyExcept(" \t\n\f\r"))
        {
            return false;
        }

        // A value after an open character reference would become part of it.
        var reference = text.LastIndexOf('&');
        return GetCharacter(0) != ValuePlaceholder || reference < 0 || text[reference..].Contains(';');
    }

    private bool AddValue(int start)
    {
        if (MarkupElementRules.HoldsOnlyItsParts(GetOpenElementName()))
        {
            return false;
        }

        MarkOpenElements();
        _tokens.Add(new Token(TokenKind.Value, start, _position));
        return true;
    }

    private bool ReadComment()
    {
        if (!_markup.AsSpan(_position).StartsWith("<!--", StringComparison.Ordinal))
        {
            return false;
        }

        var contentStart = _position + 4;
        var length = _markup.AsSpan(contentStart).IndexOf("-->", StringComparison.Ordinal);
        if (length < 0)
        {
            return false;
        }

        // A browser ends a comment at some more places.
        var content = _markup.AsSpan(contentStart, length);
        _position = contentStart + length + 3;
        return !content.StartsWith(">") && !content.StartsWith("->") && !content.Contains("--!>", StringComparison.Ordinal) &&
               !content.Contains(ValuePlaceholder);
    }

    private bool ReadEndTag()
    {
        var start = _position;
        _position += 2;
        var name = ReadName();
        SkipWhiteSpace();
        if (GetCharacter(0) != '>' || name != GetOpenElementName())
        {
            return false;
        }

        _position++;
        CloseElement(start);
        return true;
    }

    private bool ReadStartTag()
    {
        var start = _position++;
        var name = ReadName();
        var isSvg = IsInSvg();
        if (name.Length == 0 || !MarkupElementRules.IsKnown(name, isSvg) || !CanOpen(name, isSvg))
        {
            return false;
        }

        var firstAttribute = _attributes.Count;
        if (!ReadAttributes(out var isSelfClosing))
        {
            return false;
        }

        var tokenIndex = _tokens.Count;
        _tokens.Add(new Token(TokenKind.OpenElement, start, _position)
        {
            Name = name,
            IsSvg = isSvg || name == "svg",
            FirstAttribute = firstAttribute,
            AttributeCount = _attributes.Count - firstAttribute
        });
        _openElements.Add(tokenIndex);
        for (var index = firstAttribute; index < _attributes.Count; index++)
        {
            if (_markup.AsSpan(_attributes[index].Start, _attributes[index].Length).Contains(ValuePlaceholder))
            {
                MarkOpenElements();
                break;
            }
        }

        if ((isSelfClosing && (isSvg || name == "svg")) || (!isSvg && MarkdownTextBlocks.IsVoidElement(name)))
        {
            CloseElement(_position);
            return true;
        }

        return name != "style" || SkipStyle();
    }

    private bool CanOpen(string name, bool isSvg)
    {
        if (_openElements.Count == MaximumDepth)
        {
            return false;
        }

        var parent = GetOpenElementName();
        if (isSvg ? parent is "title" or "desc" : !MarkupElementRules.CanStandIn(name, parent))
        {
            return false;
        }

        // A link closes the link it stands in, and a button the button.
        if (name is "a" or "button" && _openElements.Exists(index => _tokens[index].Name == name))
        {
            return false;
        }

        if (isSvg || !MarkupElementRules.ClosesParagraph(name))
        {
            return true;
        }

        for (var index = _openElements.Count - 1; index >= 0; index--)
        {
            switch (_tokens[_openElements[index]].Name)
            {
                case MarkupElementRules.ForeignObject:
                    return true;
                case "p":
                    return false;
            }
        }

        return true;
    }

    private bool ReadAttributes(out bool isSelfClosing)
    {
        isSelfClosing = false;
        var firstAttribute = _attributes.Count;
        while (true)
        {
            var hasWhiteSpace = SkipWhiteSpace();
            switch (GetCharacter(0))
            {
                case '>':
                    _position++;
                    return true;

                case '/' when GetCharacter(1) == '>':
                    _position += 2;
                    isSelfClosing = true;
                    return true;
            }

            var nameStart = _position;
            while (IsAttributeNameCharacter(GetCharacter(0)))
            {
                _position++;
            }

            if (!hasWhiteSpace || _position == nameStart)
            {
                return false;
            }

            var name = _markup[nameStart.._position];
            for (var index = firstAttribute; index < _attributes.Count; index++)
            {
                if (_attributes[index].Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            if (!ReadAttributeValue(name))
            {
                return false;
            }
        }
    }

    private bool ReadAttributeValue(string name)
    {
        var nameEnd = _position;
        SkipWhiteSpace();
        if (GetCharacter(0) != '=')
        {
            _position = nameEnd;
            _attributes.Add(new AttributeSpan(name, nameEnd, 0));
            return true;
        }

        _position++;
        SkipWhiteSpace();
        var quote = GetCharacter(0);
        if (quote is '"' or '\'')
        {
            var start = _position + 1;
            var length = _markup.AsSpan(start).IndexOf(quote);
            if (length < 0)
            {
                return false;
            }

            _attributes.Add(new AttributeSpan(name, start, length));
            _position = start + length + 1;
            return true;
        }

        var valueStart = _position;
        while (_position < _markup.Length && !IsWhiteSpace(_markup[_position]) && _markup[_position] != '>')
        {
            if (_markup[_position] is '"' or '\'' or '<' or '=' or '`' or ValuePlaceholder)
            {
                return false;
            }

            _position++;
        }

        _attributes.Add(new AttributeSpan(name, valueStart, _position - valueStart));
        return _position > valueStart;
    }

    // The content of a style element in HTML is not markup, but in SVG it is, so it must read the same both ways.
    private bool SkipStyle()
    {
        var length = _markup.AsSpan(_position).IndexOfAny('<', ValuePlaceholder);
        if (length < 0)
        {
            return false;
        }

        _position += length;
        return GetCharacter(1) == '/';
    }

    private void CloseElement(int start)
    {
        var openIndex = _openElements[^1];
        _openElements.RemoveAt(_openElements.Count - 1);
        _tokens.Add(new Token(TokenKind.CloseElement, start, _position) { HasValue = _tokens[openIndex].HasValue });
    }

    private void MarkOpenElements()
    {
        for (var index = _openElements.Count - 1; index >= 0 && !_tokens[_openElements[index]].HasValue; index--)
        {
            _tokens[_openElements[index]] = _tokens[_openElements[index]] with { HasValue = true };
        }
    }

    private bool IsInSvg() => _openElements.Count > 0 && _tokens[_openElements[^1]] is { IsSvg: true, Name: not MarkupElementRules.ForeignObject };

    private string? GetOpenElementName() => _openElements.Count > 0 ? _tokens[_openElements[^1]].Name : null;

    private string ReadName()
    {
        var start = _position;
        while (char.IsAsciiLetterOrDigit(GetCharacter(0)) || (_position > start && GetCharacter(0) == '-'))
        {
            _position++;
        }

        return _markup[start.._position];
    }

    private bool SkipWhiteSpace()
    {
        var start = _position;
        while (IsWhiteSpace(GetCharacter(0)))
        {
            _position++;
        }

        return _position > start;
    }

    // The end of the markup reads as a control character, which no tag, name or white space has.
    private char GetCharacter(int offset) => _position + offset < _markup.Length ? _markup[_position + offset] : '\u001A';

    private static bool IsWhiteSpace(char character) => character is ' ' or '\t' or '\n' or '\f' or '\r';

    private static bool IsAttributeNameCharacter(char character) =>
        character > ' ' && character is not ('"' or '\'' or '>' or '/' or '=' or '<' or '\u007F');

    private ImmutableArray<MarkupTemplateFrame> CreateFrames()
    {
        var frames = ImmutableArray.CreateBuilder<MarkupTemplateFrame>();
        var valueIndex = 0;
        var markupStart = 0;
        foreach (var token in _tokens)
        {
            if (token.Kind != TokenKind.Value && !token.HasValue)
            {
                continue;
            }

            if (token.Start > markupStart)
            {
                frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.Markup, _markup[markupStart..token.Start]));
            }

            markupStart = token.End;
            switch (token.Kind)
            {
                case TokenKind.Value:
                    frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.Value, ValueIndex: valueIndex++));
                    break;

                case TokenKind.CloseElement:
                    frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.CloseElement));
                    break;

                default:
                    if (!AddElement(token, frames, ref valueIndex))
                    {
                        return default;
                    }

                    break;
            }
        }

        if (markupStart < _markup.Length)
        {
            frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.Markup, _markup[markupStart..]));
        }

        return frames.ToImmutable();
    }

    private bool AddElement(Token element, ImmutableArray<MarkupTemplateFrame>.Builder frames, ref int valueIndex)
    {
        if (!MarkupElementRules.CanHoldValue(element.Name, element.IsSvg))
        {
            return false;
        }

        frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.OpenElement, element.Name));
        for (var index = 0; index < element.AttributeCount; index++)
        {
            var attribute = _attributes[element.FirstAttribute + index];
            if (!MarkupElementRules.CanSetAttribute(attribute.Name, element.IsSvg) ||
                !TryReadParts(_markup.AsSpan(attribute.Start, attribute.Length), ref valueIndex, out var parts))
            {
                return false;
            }

            frames.Add(new MarkupTemplateFrame(MarkupTemplateFrameKind.Attribute, attribute.Name, Parts: parts));
        }

        return true;
    }

    private static bool TryReadParts(ReadOnlySpan<char> value, ref int valueIndex, out ImmutableArray<MarkupTemplatePart> parts)
    {
        var builder = ImmutableArray.CreateBuilder<MarkupTemplatePart>();
        while (true)
        {
            var length = value.IndexOf(ValuePlaceholder);
            if (!TryDecode(length < 0 ? value : value[..length], out var text))
            {
                parts = default;
                return false;
            }

            if (text.Length > 0)
            {
                builder.Add(new MarkupTemplatePart(text));
            }

            if (length < 0)
            {
                parts = builder.ToImmutable();
                return true;
            }

            builder.Add(new MarkupTemplatePart(null, valueIndex++));
            value = value[(length + 1)..];
        }
    }

    // Decodes only complete character references that .NET and a browser read as the same characters.
    private static bool TryDecode(ReadOnlySpan<char> value, out string text)
    {
        text = value.ToString();
        for (var rest = value; rest.IndexOf('&') is >= 0 and var start; )
        {
            rest = rest[start..];
            var end = rest.IndexOf(';');
            if (end < 0)
            {
                return false;
            }

            var reference = rest[..(end + 1)].ToString();
            var decoded = WebUtility.HtmlDecode(reference);
            if (!CharacterReference().IsMatch(reference) || decoded == reference ||
                char.IsControl(decoded[0]) || (decoded.Length == 1 && char.IsSurrogate(decoded[0])))
            {
                return false;
            }

            rest = rest[(end + 1)..];
        }

        text = WebUtility.HtmlDecode(text);
        return true;
    }

    // Without the two names of HTML 4 that HTML 5 gives another character.
    [GeneratedRegex("^&(?!lang;|rang;)(?:[A-Za-z][A-Za-z0-9]*|#[0-9]+|#[xX][0-9A-Fa-f]+);$")]
    private static partial Regex CharacterReference();

    private enum TokenKind
    {
        Value,
        OpenElement,
        CloseElement
    }

    private readonly record struct Token(TokenKind Kind, int Start, int End)
    {
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets whether the element is an SVG element, which includes the outermost one.</summary>
        public bool IsSvg { get; init; }

        /// <summary>Gets whether the element or its content has a value.</summary>
        public bool HasValue { get; init; }

        public int FirstAttribute { get; init; }

        public int AttributeCount { get; init; }
    }

    private readonly record struct AttributeSpan(string Name, int Start, int Length);
}
