namespace Namotion.Devices.Matter.HomeBlaze.Commissioning;

/// <summary>Checks a Thread dataset that a user pasted.</summary>
internal static class MatterThreadDataset
{
    /// <summary>
    /// Gets the dataset without white space, as a border router or another app may wrap it, or null when it is not an
    /// even number of hex digits.
    /// </summary>
    public static string? Normalize(string? dataset)
    {
        if (string.IsNullOrWhiteSpace(dataset))
        {
            return null;
        }

        var digits = new System.Text.StringBuilder(dataset.Length);
        foreach (var character in dataset)
        {
            if (char.IsWhiteSpace(character))
            {
                continue;
            }

            if (!char.IsAsciiHexDigit(character))
            {
                return null;
            }

            digits.Append(character);
        }

        return digits.Length % 2 == 0 ? digits.ToString() : null;
    }
}
