using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>Rules for the text of names and selector values, so a value cannot look like another and silently match nothing.</summary>
internal static class SelectorText
{
    /// <summary>Whether the text is empty, is whitespace only, has leading or trailing whitespace, or contains a control or format character.</summary>
    public static bool IsInvalid(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]))
        {
            return true;
        }

        return ContainsInvisibleCharacter(text);
    }

    /// <summary>
    /// Throws an <see cref="AuthorizationException"/> when the text is not a valid name or selector value: with
    /// <paramref name="emptyMessage"/> when it is null, empty or whitespace only, and otherwise, when it has leading or
    /// trailing whitespace or a control or format character, with <paramref name="invalidMessageFormat"/>, in which
    /// <c>{0}</c> stands for the text.
    /// </summary>
    public static void ThrowIfInvalid([NotNull] string? text, string emptyMessage, string invalidMessageFormat)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new AuthorizationException(emptyMessage);
        }

        if (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || ContainsInvisibleCharacter(text))
        {
            throw new AuthorizationException(string.Format(CultureInfo.InvariantCulture, invalidMessageFormat, text));
        }
    }

    /// <summary>Whether the text contains a character of the Unicode category control or format.</summary>
    public static bool ContainsInvisibleCharacter(string text)
    {
        foreach (var character in text)
        {
            var category = char.GetUnicodeCategory(character);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                return true;
            }
        }

        return false;
    }
}
