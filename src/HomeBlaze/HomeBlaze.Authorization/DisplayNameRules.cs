using System.Buffers;
using System.Globalization;
using System.Text;

namespace HomeBlaze.Authorization;

/// <summary>The rule for the display names of users, which people read but nothing compares.</summary>
public static class DisplayNameRules
{
    /// <summary>The maximum length of a display name, in UTF-16 code units.</summary>
    public const int MaximumLength = 100;

    // Enough for the marks a script stacks on one letter, such as Vietnamese or Tibetan, but not for text that covers the lines around it.
    private const int MaximumConsecutiveMarks = 4;

    private const string CharacterError = "The display name contains a control, invisible, private use or unassigned character.";

    // Format holds the zero-width characters and the bidirectional controls, such as U+202E.
    private static readonly UnicodeCategory[] RefusedCategories =
    [
        UnicodeCategory.Control,
        UnicodeCategory.Format,
        UnicodeCategory.LineSeparator,
        UnicodeCategory.ParagraphSeparator,
        UnicodeCategory.PrivateUse,
        UnicodeCategory.OtherNotAssigned
    ];

    // Letters and symbols that render blank: the Hangul fillers and the blank Braille pattern.
    private static readonly int[] BlankCharacters = [0x115F, 0x1160, 0x2800, 0x3164, 0xFFA0];

    /// <summary>Gets <paramref name="displayName"/> trimmed, or null when it is null or only white space.</summary>
    public static string? Normalize(string? displayName) =>
        string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim();

    /// <summary>
    /// Gets why <paramref name="displayName"/>, normalized with <see cref="Normalize"/>, cannot be a display
    /// name, or null; null is none. Letters of any script are allowed; refused are more than
    /// <see cref="MaximumLength"/> code units, invalid UTF-16, control, format (such as zero-width and
    /// bidirectional controls), line separator, paragraph separator, private use and unassigned characters, more than four
    /// marks in a row, and a name of only marks, spaces and characters that render blank, such as the Hangul fillers.
    /// </summary>
    public static string? GetError(string? displayName)
    {
        if (displayName is null)
        {
            return null;
        }

        if (displayName.Length > MaximumLength)
        {
            return $"A display name has at most {MaximumLength} characters.";
        }

        var hasVisibleCharacter = false;
        var consecutiveMarks = 0;
        var remaining = displayName.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out var rune, out var charsConsumed) != OperationStatus.Done)
            {
                return CharacterError;
            }

            var category = Rune.GetUnicodeCategory(rune);
            if (Array.IndexOf(RefusedCategories, category) >= 0)
            {
                return CharacterError;
            }

            if (IsMark(category))
            {
                if (++consecutiveMarks > MaximumConsecutiveMarks)
                {
                    return $"The display name stacks more than {MaximumConsecutiveMarks} marks on a character.";
                }
            }
            else
            {
                consecutiveMarks = 0;
                hasVisibleCharacter |= category != UnicodeCategory.SpaceSeparator && Array.IndexOf(BlankCharacters, rune.Value) < 0;
            }

            remaining = remaining[charsConsumed..];
        }

        return hasVisibleCharacter ? null : "The display name has no visible character.";
    }

    private static bool IsMark(UnicodeCategory category) =>
        category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
}
