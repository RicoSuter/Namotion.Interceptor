namespace Namotion.Devices.SunSpec.Discovery;

/// <summary>
/// Reads the manufacturer and model of a unit from the registers discovery read.
/// </summary>
internal static class SunSpecCommonIdentity
{
    /// <summary>
    /// Gets the manufacturer and model from the Common model the chain starts with, or <c>null</c> without one. The
    /// Common model holds them in registers 2 to 17 and 18 to 33, counting from the ID register.
    /// </summary>
    public static (string? Manufacturer, string? Model) Read(SunSpecChain chain)
        => chain.Models is [{ ModelId: 1, Registers.Length: >= 34 } common, ..]
            ? (ReadString(common.Registers, 2, 16), ReadString(common.Registers, 18, 16))
            : (null, null);

    private static string ReadString(ushort[] registers, int offset, int count)
    {
        Span<char> characters = stackalloc char[count * 2];
        for (var index = 0; index < count; index++)
        {
            characters[index * 2] = (char)(registers[offset + index] >> 8);
            characters[index * 2 + 1] = (char)(registers[offset + index] & 0xFF);
        }

        var end = characters.IndexOf('\0');
        return new string((end < 0 ? characters : characters[..end]).Trim());
    }
}
