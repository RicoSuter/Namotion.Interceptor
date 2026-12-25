using System.Text;

namespace Namotion.Devices.Matter.HomeBlaze.Commissioning;

/// <summary>Checks a Thread dataset that a user pasted.</summary>
internal static class MatterThreadDataset
{
    // What ot-ctl prints after the dataset; a single-line field joins it to the hex without a line break.
    private const string OtCtlDone = "Done";

    /// <summary>
    /// Gets the dataset without white space, as a border router or another app may wrap it, and without the
    /// <c>Done</c> that <c>ot-ctl dataset active -x</c> prints after it, or null when it is not an even number of hex digits.
    /// </summary>
    public static string? Normalize(string? dataset) => Check(dataset, out var normalized) is null ? normalized : null;

    /// <summary>Gets why a dataset cannot be saved, or null when it can or is empty.</summary>
    public static string? GetError(string? dataset)
        => string.IsNullOrWhiteSpace(dataset) ? null : Check(dataset, out _);

    private static string? Check(string? dataset, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(dataset))
        {
            return "Enter the dataset.";
        }

        var digits = new StringBuilder(dataset.Length);
        foreach (var character in dataset)
        {
            if (!char.IsWhiteSpace(character))
            {
                digits.Append(character);
            }
        }

        // "Done" holds letters that are no hex digits, so it never ends a valid dataset.
        if (digits.Length > OtCtlDone.Length && digits.ToString(digits.Length - OtCtlDone.Length, OtCtlDone.Length) == OtCtlDone)
        {
            digits.Length -= OtCtlDone.Length;
        }

        for (var index = 0; index < digits.Length; index++)
        {
            if (!char.IsAsciiHexDigit(digits[index]))
            {
                return "The dataset may only hold hex digits. Copy only the hex text the border router exports.";
            }
        }

        if (digits.Length % 2 != 0)
        {
            return "The dataset must be hex digits, two per byte, such as 0e080000000000010000.";
        }

        normalized = digits.ToString();
        return null;
    }
}
