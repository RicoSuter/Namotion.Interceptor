namespace Namotion.ZWave.Generator.Planning;

/// <summary>The C# mapping of an unsigned big-endian integer of 1 to 4 bytes.</summary>
/// <param name="TypeName">The C# type that holds the integer.</param>
/// <param name="MethodSuffix">The suffix of the ZWaveReader.TryRead and ZWaveEncoding.Write methods of the width.</param>
/// <param name="Zero">The literal 0 of <paramref name="TypeName"/>.</param>
internal sealed record IntegerWidth(string TypeName, string MethodSuffix, string Zero)
{
    private static readonly IntegerWidth[] Widths =
    [
        new("byte", "Byte", "(byte)0"),
        new("ushort", "UInt16", "(ushort)0"),
        new("uint", "UInt24", "0u"),
        new("uint", "UInt32", "0u")
    ];

    /// <summary>Gets the mapping of an integer of <paramref name="width"/> bytes, 1 to 4.</summary>
    public static IntegerWidth Get(int width) => Widths[width - 1];
}
