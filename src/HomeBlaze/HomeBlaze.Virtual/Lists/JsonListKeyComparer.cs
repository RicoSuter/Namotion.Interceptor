using System.Globalization;

namespace HomeBlaze.Virtual.Lists;

/// <summary>
/// The order of the children of a list, independent of the order of the answer: keys that are numbers first, by their value,
/// then the other keys ordinally. Two numbers of the same value, such as 01 and 1, are ordered ordinally.
/// </summary>
internal sealed class JsonListKeyComparer : IComparer<string>
{
    private JsonListKeyComparer()
    {
    }

    /// <summary>The comparer.</summary>
    public static JsonListKeyComparer Instance { get; } = new();

    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        var xIsNumber = TryParse(x, out var xNumber);
        var yIsNumber = TryParse(y, out var yNumber);
        if (xIsNumber != yIsNumber)
        {
            return xIsNumber ? -1 : 1;
        }

        if (xIsNumber && xNumber.CompareTo(yNumber) is var byValue and not 0)
        {
            return byValue;
        }

        return string.CompareOrdinal(x, y);
    }

    private static bool TryParse(string? key, out decimal number) =>
        decimal.TryParse(key, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
}
