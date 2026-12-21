namespace Namotion.Devices.ZWave;

/// <summary>Formats Z-Wave identifiers for display.</summary>
internal static class ZWaveFormatting
{
    /// <summary>Formats a product identity as <c>manufacturer:type:id</c> in hexadecimal, such as <c>0086:0001:005A</c>.</summary>
    public static string FormatProductCode(ushort manufacturerId, ushort productType, ushort productId) =>
        $"{manufacturerId:X4}:{productType:X4}:{productId:X4}";

    /// <summary>Masks a home ID except its last byte, such as <c>******01</c>, so that it can be shown without identifying the network.</summary>
    public static string MaskHomeId(uint homeId) => $"******{homeId & 0xFF:X2}";
}
