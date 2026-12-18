using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Namotion.Interceptor.Authorization.Internal;

/// <summary>Rules for the text of names and selector values, so a value cannot look like another and silently match nothing.</summary>
internal static class SelectorText
{
    /// <summary>
    /// Throws an <see cref="AuthorizationException"/> when the text is not a valid name or selector value: with
    /// <paramref name="emptyMessageFormat"/> when it is null, empty or whitespace only, and otherwise, when it has leading
    /// or trailing whitespace or a control or format character, with <paramref name="invalidMessageFormat"/>. In both,
    /// <c>{0}</c> stands for the text and <c>{1}</c> for <paramref name="owner"/>.
    /// </summary>
    /// <remarks>Pass a user-defined name, such as the owning role's, as <paramref name="owner"/>, never inside a format: a brace in it would break the format.</remarks>
    public static void ThrowIfInvalid([NotNull] string? text, string emptyMessageFormat, string invalidMessageFormat, string? owner = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new AuthorizationException(string.Format(CultureInfo.InvariantCulture, emptyMessageFormat, text, owner));
        }

        if (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]) || ContainsInvisibleCharacter(text))
        {
            throw new AuthorizationException(string.Format(CultureInfo.InvariantCulture, invalidMessageFormat, text, owner));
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
