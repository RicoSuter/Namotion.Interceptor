using System.Diagnostics.CodeAnalysis;

namespace HomeBlaze.Authorization.Abstractions;

/// <summary>Reads the name of the property from the source text of a getter such as <c>static device => device.Title</c>.</summary>
internal static class GetterText
{
    private const string StaticKeyword = "static";

    /// <summary>
    /// Gets the name of the property that the getter reads, when the text is <c>[static] parameter => parameter.Property</c>,
    /// with the parameter in parentheses or not and any whitespace.
    /// </summary>
    public static bool TryParsePropertyName(string getterText, [NotNullWhen(true)] out string? propertyName)
    {
        propertyName = null;
        var text = WithoutStaticKeyword(getterText.AsSpan().Trim());
        var arrow = text.IndexOf("=>", StringComparison.Ordinal);
        if (arrow < 0)
        {
            return false;
        }

        var parameter = WithoutParentheses(text[..arrow].Trim());
        var body = text[(arrow + 2)..].Trim();
        if (!IsIdentifier(parameter) || !body.StartsWith(parameter, StringComparison.Ordinal) ||
            body.Length <= parameter.Length || body[parameter.Length] != '.')
        {
            return false;
        }

        var property = body[(parameter.Length + 1)..];
        propertyName = IsIdentifier(property) ? property.ToString() : null;
        return propertyName is not null;
    }

    private static ReadOnlySpan<char> WithoutStaticKeyword(ReadOnlySpan<char> text) =>
        text.StartsWith(StaticKeyword, StringComparison.Ordinal) && text.Length > StaticKeyword.Length && char.IsWhiteSpace(text[StaticKeyword.Length])
            ? text[StaticKeyword.Length..].TrimStart()
            : text;

    private static ReadOnlySpan<char> WithoutParentheses(ReadOnlySpan<char> parameter) =>
        parameter.Length >= 2 && parameter[0] == '(' && parameter[^1] == ')' ? parameter[1..^1].Trim() : parameter;

    private static bool IsIdentifier(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !(char.IsLetter(text[0]) || text[0] == '_'))
        {
            return false;
        }

        foreach (var character in text)
        {
            if (!(char.IsLetterOrDigit(character) || character == '_'))
            {
                return false;
            }
        }

        return true;
    }
}
