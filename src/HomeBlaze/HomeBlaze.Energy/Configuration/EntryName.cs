using System.Buffers;

namespace HomeBlaze.Energy.Configuration;

/// <summary>
/// The name of a load or circuit of an energy manager. It is a part of the address of the entry, so it must not be blank or contain a character that
/// has a meaning in addresses: <c>/</c>, <c>[</c>, <c>]</c> or <c>%</c>.
/// </summary>
public static class EntryName
{
    private static readonly SearchValues<char> AddressCharacters = SearchValues.Create("/[]%");

    /// <summary>
    /// Whether an entry with this name is found at its address.
    /// </summary>
    public static bool IsValid(string? name) => !string.IsNullOrWhiteSpace(name) && name.AsSpan().IndexOfAny(AddressCharacters) < 0;

    /// <summary>
    /// Creates a valid name that is as close as possible to a title.
    /// </summary>
    /// <returns>Null when nothing of the title is left.</returns>
    public static string? Create(string title)
    {
        var name = string.Join(' ', title.Split([' ', '/', '[', ']', '%'], StringSplitOptions.RemoveEmptyEntries));
        return IsValid(name) ? name : null;
    }
}
