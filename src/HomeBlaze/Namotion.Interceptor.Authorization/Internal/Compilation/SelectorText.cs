using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Namotion.Interceptor.Authorization.Internal.Compilation;

/// <summary>Rules for the text of names and selector values, so a value cannot look like another and silently match nothing.</summary>
internal static class SelectorText
{
    /// <summary>
    /// Throws an <see cref="AuthorizationException"/> when the text is not a valid name or selector value: when it is null,
    /// empty or whitespace only, or when it has leading or trailing whitespace or a control or format character. The
    /// message starts with <paramref name="use"/>, which says where the text is used, such as <c>A role has the name</c>.
    /// </summary>
    public static void ThrowIfInvalid([NotNull] string? text, string use)
    {
        if (string.IsNullOrEmpty(text) || char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || ContainsInvisibleCharacter(text))
        {
            throw new AuthorizationException($"{use} '{text}', which is empty or has leading or trailing whitespace or an invisible character.");
        }
    }

    /// <summary>Whether the text contains a character of the Unicode category control or format.</summary>
    private static bool ContainsInvisibleCharacter(string text)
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
