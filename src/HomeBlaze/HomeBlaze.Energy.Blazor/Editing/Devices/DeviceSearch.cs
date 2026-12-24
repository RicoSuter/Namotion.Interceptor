namespace HomeBlaze.Energy.Blazor.Editing.Devices;

/// <summary>Searches the values that an owner can choose from.</summary>
internal static class DeviceSearch
{
    /// <summary>
    /// Gets the addresses of the values whose name or address has all words of the text. Without a text it leaves out those of use only to who looks
    /// for them and those that are used already. A typed address that is not among the values comes first, for a device that is offline.
    /// </summary>
    public static IReadOnlyList<string> Find(IReadOnlyList<DeviceValue> values, string? text, IEnumerable<string> usedPaths)
    {
        var words = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            return [.. values.Where(value => value.Rank < DeviceValue.OnlyWhenSearchedRank).Select(value => value.Path).Except(usedPaths)];
        }

        var found = values
            .Where(value => Array.TrueForAll(
                words, word => value.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) || value.Path.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .Select(value => value.Path);
        var address = text!.Trim();
        return address.StartsWith('/') && address.Length > 1 ? [.. found.Prepend(address).Distinct()] : [.. found];
    }
}
