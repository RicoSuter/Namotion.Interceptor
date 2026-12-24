namespace Namotion.ZWave.CommandClasses;

/// <summary>
/// Converts the members of generated report records into the numbers of <see cref="ZWaveReportValue"/>.
/// </summary>
internal static class ZWaveReportValues
{
    /// <summary>Gets 1 for a set flag, 0 for a cleared one, or null when the report lacks it.</summary>
    public static decimal? Number(bool? flag) => flag switch
    {
        true => 1m,
        false => 0m,
        null => null
    };

    /// <summary>Decodes a decimal, or returns null when the report lacks it or its size is not 1 to 4 bytes.</summary>
    public static decimal? DecodeNumber(ReadOnlyMemory<byte>? value, byte? precision)
        => value is { } bytes && precision is { } digits ? ZWaveNumber.Decode(bytes.Span, digits) : null;

    /// <summary>
    /// Decodes a decimal from the first <paramref name="size"/> bytes of a value block that takes the rest of the report, or
    /// returns null when the report lacks it, the block is shorter, or the size is not 1 to 4 bytes.
    /// </summary>
    public static decimal? DecodeNumber(ReadOnlyMemory<byte>? value, byte? precision, byte? size)
        => value is { } bytes && size is { } length && length <= bytes.Length ? DecodeNumber(bytes[..length], precision) : null;
}
